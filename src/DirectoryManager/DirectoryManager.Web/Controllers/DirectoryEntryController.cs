using DirectoryManager.Web.Extensions;
using System.Net;
using System.Text.RegularExpressions;
using DirectoryManager.Common.Helpers;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Helpers;
using DirectoryManager.DisplayFormatting.Models;
using DirectoryManager.Utilities;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Web.Charting;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Models.Reviews;
using DirectoryManager.Web.Services.Interfaces;
using DirectoryManager.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using DirectoryEntry = DirectoryManager.Data.Models.DirectoryEntry;

namespace DirectoryManager.Web.Controllers
{
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    public class DirectoryEntryController : BaseController
    {
        // -------------------------------------------------------------------------
        // Fields
        // -------------------------------------------------------------------------
        private readonly UserManager<ApplicationUser> userManager;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly ISubcategoryRepository subCategoryRepository;
        private readonly ICategoryRepository categoryRepository;
        private readonly IDirectoryEntriesAuditRepository auditRepository;
        private readonly ITagRepository tagRepo;
        private readonly IDirectoryEntryTagRepository entryTagRepo;
        private readonly ICacheService cacheService;
        private readonly ISponsoredListingRepository sponsoredListingRepository;
        private readonly IMemoryCache cache;
        private readonly IDirectoryEntryReviewRepository reviewRepository;
        private readonly ISubmissionRepository submissionRepository;
        private readonly IUrlResolutionService urlResolver;
        private readonly IDirectoryEntryReviewCommentRepository reviewCommentRepository;
        private readonly IAdditionalLinkRepository additionalLinkRepo;
        private readonly IDirectoryEntryAdditionalSubcategoryRepository additionalSubcategoryRepo;
        private readonly IDirectoryEntryGuaranteeRepository guaranteeRepo;
        private readonly IProcessorRepository processorRepository;
        private readonly IStaticPublishService staticPublish;
        private readonly IStaticPublishRepository staticPublishRepository;
        private readonly IFoundedDateLookupService? foundedDateLookup;

        // -------------------------------------------------------------------------
        // Constructor
        // -------------------------------------------------------------------------
        public DirectoryEntryController(
            UserManager<ApplicationUser> userManager,
            IDirectoryEntryRepository entryRepository,
            ISubcategoryRepository subCategoryRepository,
            ICategoryRepository categoryRepository,
            IDirectoryEntriesAuditRepository auditRepository,
            ITagRepository tagRepo,
            IDirectoryEntryTagRepository entryTagRepo,
            ICacheService cacheService,
            ISponsoredListingRepository sponsoredListingRepository,
            IMemoryCache cache,
            IDirectoryEntryReviewRepository reviewRepository,
            ISubmissionRepository submissionRepository,
            IUrlResolutionService urlResolver,
            IDirectoryEntryReviewCommentRepository reviewCommentRepository,
            IAdditionalLinkRepository additionalLinkRepo,
            IDirectoryEntryGuaranteeRepository guaranteeRepo,
            IProcessorRepository processorRepository,
            IDirectoryEntryAdditionalSubcategoryRepository additionalSubcategoryRepo,
            IStaticPublishService staticPublish,
            IStaticPublishRepository staticPublishRepository,
            IFoundedDateLookupService? foundedDateLookup = null)
            : base(cache)
        {
            this.foundedDateLookup = foundedDateLookup;
            this.staticPublish = staticPublish;
            this.staticPublishRepository = staticPublishRepository;
            this.userManager = userManager;
            this.directoryEntryRepository = entryRepository;
            this.subCategoryRepository = subCategoryRepository;
            this.categoryRepository = categoryRepository;
            this.auditRepository = auditRepository;
            this.tagRepo = tagRepo;
            this.entryTagRepo = entryTagRepo;
            this.cache = cache;
            this.sponsoredListingRepository = sponsoredListingRepository;
            this.cacheService = cacheService;
            this.reviewRepository = reviewRepository;
            this.submissionRepository = submissionRepository;
            this.urlResolver = urlResolver;
            this.reviewCommentRepository = reviewCommentRepository;
            this.additionalLinkRepo = additionalLinkRepo;
            this.guaranteeRepo = guaranteeRepo;
            this.processorRepository = processorRepository;
            this.additionalSubcategoryRepo = additionalSubcategoryRepo;
        }

        // -------------------------------------------------------------------------
        // Public Actions
        // -------------------------------------------------------------------------
        [Route("directoryentry/index")]
        public async Task<IActionResult> Index(int? subCategoryId = null)
        {
            var entries = await this.directoryEntryRepository.GetAllAsync();

            if (subCategoryId.HasValue)
            {
                entries = entries
                    .Where(e => e.SubCategory != null && e.SubCategory.SubCategoryId == subCategoryId.Value)
                    .ToList();
            }

            entries = entries.OrderBy(e => e.Name).ToList();

            this.ViewBag.SubCategories = (await this.subCategoryRepository.GetAllDtoAsync())
                .OrderBy(sc => sc.CategoryName)
                .ThenBy(sc => sc.Name)
                .ToList();

            return this.View(entries);
        }
        // NOTE: there is intentionally no hard-delete endpoint. Deleting an entry cascaded into its
        // invoices/sponsorships/reviews (or failed on FKs); set its status to Removed instead.
        // Listing reports (charts by date, country, trust) live in ListingReportController.


        /// <summary>Admin listing search: name or URL, full or partial, any status. Results link to the edit page.</summary>
        [HttpGet]
        [Route("directoryentry/search")]
        public async Task<IActionResult> Search(string? q)
        {
            this.ViewBag.Query = q?.Trim() ?? string.Empty;
            var results = string.IsNullOrWhiteSpace(q)
                ? new List<DirectoryEntry>()
                : await this.directoryEntryRepository.AdminSearchAsync(q, 200);
            return this.View(results);
        }

        [HttpGet]
        [Route("directoryentry/create")]
        public async Task<IActionResult> Create()
        {
            await this.LoadLists();
            await this.LoadTagCheckboxesAsync(new HashSet<int>());

            var vm = new DirectoryEntryEditViewModel
            {
                DirectoryStatus = DirectoryStatus.Unknown,
                SubCategoryId = 0,
                SelectedTagIds = new List<int>()
            };

            return this.View(vm);
        }

        [HttpPost]
        [Route("directoryentry/create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(DirectoryEntryEditViewModel vm)
        {
            this.ValidateAdditionalSubcategories(vm);

            var normalizedAdditional = NormalizeAdditionalLinks(vm.AdditionalLinks, IntegerConstants.MaxAdditionalLinks);
            this.ValidateUniqueLinks(vm, normalizedAdditional);

            for (int i = 0; i < normalizedAdditional.Count; i++)
            {
                if (!UrlHelper.IsValidUrl(normalizedAdditional[i]))
                {
                    this.ModelState.AddModelError(string.Empty, $"Additional link {i + 1} is not a valid URL.");
                }
            }

            if (!TryParseFoundedDate(vm, out var foundedDate, out var foundedErr))
            {
                this.ModelState.AddModelError(nameof(vm.FoundedYear), foundedErr!);
            }

            await this.RejectMoneroAcceptedFillerAsync(vm.SubCategoryId, vm.Description);
            GuaranteeValidation.ValidateGuarantees(vm.Guarantees, this.ModelState, vm.Link, vm.Link2, vm.Link3);
            var cleanContacts = this.ValidateContacts(vm.Contacts);
            if (vm.Contacts is { Count: > 0 })
            {
                // One contact list on the form; the three old columns are a copy of it.
                (vm.Email, vm.Messenger, vm.Social) = DirectoryManager.Data.Helpers.ContactMethodHelper.Mirror(cleanContacts);
            }

            if (!this.ModelState.IsValid || vm.DirectoryStatus == DirectoryStatus.Unknown || vm.SubCategoryId == 0)
            {
                await this.LoadLists();
                await this.LoadTagCheckboxesAsync(NormalizeSelectedIds(vm.SelectedTagIds));
                vm.AdditionalLinks = normalizedAdditional;
                return this.View("create", vm);
            }

            var rawLink = vm.Link?.Trim() ?? string.Empty;
            var linkWithoutSlash = rawLink.TrimEnd('/');
            var linkWithSlash = linkWithoutSlash + "/";

            var existingEntryByLink =
                await this.directoryEntryRepository.GetByLinkAsync(linkWithoutSlash) ??
                await this.directoryEntryRepository.GetByLinkAsync(linkWithSlash);

            if (existingEntryByLink != null)
            {
                await this.LoadLists();
                await this.LoadTagCheckboxesAsync(NormalizeSelectedIds(vm.SelectedTagIds));
                vm.AdditionalLinks = normalizedAdditional;
                this.ModelState.AddModelError("Link", "The provided link is already used by another entry (with or without a trailing slash).");
                return this.View("create", vm);
            }

            var entryName = (vm.Name ?? string.Empty).Trim();
            var existingEntryByName = await this.directoryEntryRepository.GetByNameAsync(entryName);

            if (existingEntryByName != null)
            {
                await this.LoadLists();
                await this.LoadTagCheckboxesAsync(NormalizeSelectedIds(vm.SelectedTagIds));
                vm.AdditionalLinks = normalizedAdditional;
                this.ModelState.AddModelError("Name", "The provided name is already used by another entry.");
                return this.View("create", vm);
            }

            var model = new DirectoryEntry
            {
                CreatedByUserId = this.userManager.GetUserId(this.User) ?? string.Empty,
                SubCategoryId = vm.SubCategoryId,
                DirectoryStatus = vm.DirectoryStatus,
                Link = linkWithoutSlash,
                Name = entryName,
                DirectoryEntryKey = StringHelpers.UrlKey(entryName),
                Description = DirectoryManager.Data.Helpers.ListingText.ToAmericanSpelling(vm.Description?.Trim()),
                Note = DirectoryManager.Data.Helpers.ListingText.ToAmericanSpelling(vm.Note?.Trim()),
                Email = vm.Email?.Trim(),
                Messenger = vm.Messenger?.Trim(),
                Social = vm.Social?.Trim(),
                StreetAddress = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.StreetAddress),
                City = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.City),
                StateRegion = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.StateRegion),
                PostalCode = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.PostalCode),
                Processor = vm.Processor?.Trim(),
                LinkA = vm.LinkA?.Trim(),
                Link2 = vm.Link2?.Trim(),
                Link2A = vm.Link2A?.Trim(),
                Link3 = vm.Link3?.Trim(),
                Link3A = vm.Link3A?.Trim(),
                PgpKey = vm.PgpKey?.Trim(),
                ProofLink = vm.ProofLink?.Trim(),
                VideoLink = vm.VideoLink?.Trim(),
                SourceCodeLink = vm.SourceCodeLink?.Trim(),
                CountryCode = vm.CountryCode,
                KycPolicy = vm.KycPolicy,
                Liquidity = vm.Liquidity,
                RateType = vm.RateType,
                SiteJavaScript = vm.SiteJavaScript,
                RestrictedCountries = DirectoryManager.Data.Helpers.ListingRestrictions.NormalizeCountries(vm.RestrictedCountries),
                VpnPolicy = vm.VpnPolicy,
                TorPolicy = vm.TorPolicy,
                OtherRestrictions = DirectoryManager.Data.Helpers.ListingRestrictions.CleanOther(vm.OtherRestrictions),
                FoundedDate = foundedDate ?? await this.LookupFoundedDateAsync(vm.Link, vm.Link2, vm.Link3, vm.SourceCodeLink),
                ReviewsDisabled = vm.ReviewsDisabled,
                RequireReviewVerificationDetails = vm.RequireReviewVerificationDetails,
            };

            await this.directoryEntryRepository.CreateAsync(model);
            await this.directoryEntryRepository.SetAdminNotesAsync(model.DirectoryEntryId, vm.AdminNotes);
            await this.SyncAdditionalLinksAsync(model.DirectoryEntryId, normalizedAdditional);
            await this.SyncGuaranteesAsync(model.DirectoryEntryId, vm.Guarantees);
            await this.SaveContactsAsync(model.DirectoryEntryId, cleanContacts);
            await this.AssignTagsAsync(model.DirectoryEntryId, NormalizeSelectedIds(vm.SelectedTagIds), vm.NewTagsCsv);
            await this.SyncAdditionalSubcategoriesAsync(model.DirectoryEntryId, vm);

            this.ClearCachedItems();
            await this.staticPublish.EnqueueForEntryAsync(model.DirectoryEntryId, "listing created: " + model.Name);
            return this.RedirectToAction(nameof(this.Index));
        }

        [HttpGet]
        [Route("directoryentry/edit/{id}")]
        public async Task<IActionResult> Edit(int id)
        {
            var entry = await this.directoryEntryRepository.GetByIdAsync(id);
            if (entry == null)
            {
                return this.NotFound();
            }

            await this.LoadSubCategories();
            await this.PopulateCountryDropDownList(entry.CountryCode);

            var currentTags = await this.entryTagRepo.GetTagsForEntryAsync(id);
            var selectedIds = currentTags.Select(t => t.TagId).ToHashSet();

            await this.LoadTagCheckboxesAsync(selectedIds);

            var additional = await this.additionalLinkRepo.GetByDirectoryEntryIdAsync(id, CancellationToken.None);

            var additionalLinks = (additional ?? new List<AdditionalLink>())
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.AdditionalLinkId)
                .Select(x => x.Link)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(IntegerConstants.MaxAdditionalLinks)
                .ToList();

            while (additionalLinks.Count < IntegerConstants.MaxAdditionalLinks)
            {
                additionalLinks.Add(string.Empty);
            }

            var reviewCount = await this.reviewRepository.Query()
                .CountAsync(r => r.DirectoryEntryId == id);

            var vm = new DirectoryEntryEditViewModel
            {
                DirectoryEntryKey = entry.DirectoryEntryKey,
                DirectoryEntryId = entry.DirectoryEntryId,
                DirectoryStatus = entry.DirectoryStatus,
                SubCategoryId = entry.SubCategoryId,
                Name = entry.Name,
                Link = entry.Link,
                LinkA = entry.LinkA,
                Link2 = entry.Link2,
                Link2A = entry.Link2A,
                Link3 = entry.Link3,
                Link3A = entry.Link3A,
                ProofLink = entry.ProofLink,
                VideoLink = entry.VideoLink,
                SourceCodeLink = entry.SourceCodeLink,
                StreetAddress = entry.StreetAddress,
                City = entry.City,
                StateRegion = entry.StateRegion,
                PostalCode = entry.PostalCode,
                CountryCode = entry.CountryCode,
                KycPolicy = entry.KycPolicy,
                Liquidity = entry.Liquidity,
                RateType = entry.RateType,
                SiteJavaScript = entry.SiteJavaScript,
                RestrictedCountries = DirectoryManager.Data.Helpers.ListingRestrictions.ToInputText(entry.RestrictedCountries),
                VpnPolicy = entry.VpnPolicy,
                TorPolicy = entry.TorPolicy,
                AdminNotes = entry.AdminNotes,
                OtherRestrictions = entry.OtherRestrictions,
                Processor = entry.Processor,
                Email = entry.Email,
                Messenger = entry.Messenger,
                Social = entry.Social,
                Description = entry.Description,
                Note = entry.Note,
                PgpKey = entry.PgpKey,
                FoundedYear = entry.FoundedDate?.Year.ToString("0000"),
                FoundedMonth = entry.FoundedDate?.Month.ToString("00"),
                FoundedDay = entry.FoundedDate?.Day.ToString("00"),
                SelectedTagIds = selectedIds.ToList(),
                AdditionalLinks = additionalLinks,
                ReviewsDisabled = entry.ReviewsDisabled,
                RequireReviewVerificationDetails = entry.RequireReviewVerificationDetails,
                ReviewEmailNotificationsEnabled = entry.ReviewEmailNotificationsEnabled,
                ReviewEmailNotificationsEnabledUtc = entry.ReviewEmailNotificationsEnabledUtc,
                ReviewCount = reviewCount,
            };

            var guaranteeRows = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(id, CancellationToken.None);
            vm.Guarantees = BuildGuaranteeFormList(guaranteeRows);
            vm.Contacts = DirectoryManager.Data.Helpers.ContactMethodHelper.Merge(
                (await this.ContactRepo.GetByDirectoryEntryIdAsync(id)).Select(c => new ContactItem { Type = c.ContactType, Value = c.Value, Label = c.Label }),
                entry.Messenger,
                entry.Social,
                entry.Email).Take(DirectoryManager.Data.Helpers.ContactMethodHelper.MaxContacts).ToList();

            this.ViewBag.LastPublished = await this.staticPublishRepository.GetLastPublishForPathAsync(UrlBuilder.ListingPath(entry.DirectoryEntryKey));

            vm.AdditionalSubcategories = (await this.additionalSubcategoryRepo.GetByDirectoryEntryIdAsync(id))
                .Select(a => new AdditionalSubcategoryInput
                {
                    SubCategoryId = a.SubCategoryId,
                    Name = a.Name,
                    Link = a.Link,
                    LinkA = a.LinkA,
                    Link2 = a.Link2,
                    Link2A = a.Link2A,
                    Link3 = a.Link3,
                    Link3A = a.Link3A,
                    Description = a.Description,
                })
                .ToList();

            return this.View(vm);
        }

        [HttpPost]
        [Route("directoryentry/edit/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, DirectoryEntryEditViewModel vm)
        {
            var existingEntry = await this.directoryEntryRepository.GetByIdAsync(id);
            if (existingEntry == null)
            {
                return this.NotFound();
            }

            this.ValidateAdditionalSubcategories(vm);

            var normalizedAdditional = NormalizeAdditionalLinks(vm.AdditionalLinks, IntegerConstants.MaxAdditionalLinks);
            this.ValidateUniqueLinks(vm, normalizedAdditional);

            for (int i = 0; i < normalizedAdditional.Count; i++)
            {
                if (!UrlHelper.IsValidUrl(normalizedAdditional[i]))
                {
                    this.ModelState.AddModelError(string.Empty, $"Additional link {i + 1} is not a valid URL.");
                }
            }

            if (!TryParseFoundedDate(vm, out var foundedDate, out var foundedErr))
            {
                this.ModelState.AddModelError(nameof(vm.FoundedYear), foundedErr!);
            }

            await this.RejectMoneroAcceptedFillerAsync(vm.SubCategoryId, vm.Description);
            GuaranteeValidation.ValidateGuarantees(vm.Guarantees, this.ModelState, vm.Link, vm.Link2, vm.Link3);
            var cleanContacts = this.ValidateContacts(vm.Contacts);
            if (vm.Contacts is { Count: > 0 })
            {
                // One contact list on the form; the three old columns are a copy of it.
                (vm.Email, vm.Messenger, vm.Social) = DirectoryManager.Data.Helpers.ContactMethodHelper.Mirror(cleanContacts);
            }

            if (!this.ModelState.IsValid || vm.DirectoryStatus == DirectoryStatus.Unknown || vm.SubCategoryId == 0)
            {
                await this.LoadSubCategories();
                await this.PopulateCountryDropDownList(vm.CountryCode);
                await this.LoadTagCheckboxesAsync(NormalizeSelectedIds(vm.SelectedTagIds));
                vm.AdditionalLinks = normalizedAdditional;
                return this.View(vm);
            }

            // Pages the listing is on BEFORE the edit (old subcategory, tags, country, key) are republished too.
            var pagesBefore = await this.staticPublish.PathsForEntryAsync(id);

            existingEntry.UpdatedByUserId = this.userManager.GetUserId(this.User);
            existingEntry.SubCategoryId = vm.SubCategoryId;
            existingEntry.Link = (vm.Link ?? string.Empty).Trim();
            existingEntry.LinkA = vm.LinkA?.Trim();
            existingEntry.Link2 = vm.Link2?.Trim();
            existingEntry.Link2A = vm.Link2A?.Trim();
            existingEntry.Link3 = vm.Link3?.Trim();
            existingEntry.Link3A = vm.Link3A?.Trim();
            existingEntry.ProofLink = vm.ProofLink?.Trim();
            existingEntry.VideoLink = vm.VideoLink?.Trim();
            existingEntry.SourceCodeLink = vm.SourceCodeLink?.Trim();
            existingEntry.Name = (vm.Name ?? string.Empty).Trim();
            existingEntry.DirectoryEntryKey = StringHelpers.UrlKey(existingEntry.Name);
            existingEntry.Description = DirectoryManager.Data.Helpers.ListingText.ToAmericanSpelling(vm.Description?.Trim());
            existingEntry.Note = DirectoryManager.Data.Helpers.ListingText.ToAmericanSpelling(vm.Note?.Trim());
            existingEntry.DirectoryStatus = vm.DirectoryStatus;
            existingEntry.Email = vm.Email?.Trim();
            existingEntry.Messenger = vm.Messenger?.Trim();
            existingEntry.Social = vm.Social?.Trim();
            existingEntry.StreetAddress = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.StreetAddress);
            existingEntry.City = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.City);
            existingEntry.StateRegion = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.StateRegion);
            existingEntry.PostalCode = DirectoryManager.Data.Helpers.PostalAddress.Clean(vm.PostalCode);
            existingEntry.Processor = vm.Processor?.Trim();
            existingEntry.CountryCode = vm.CountryCode;
            existingEntry.KycPolicy = vm.KycPolicy;
            existingEntry.Liquidity = vm.Liquidity;
            existingEntry.RateType = vm.RateType;
            existingEntry.SiteJavaScript = vm.SiteJavaScript;
            existingEntry.RestrictedCountries = DirectoryManager.Data.Helpers.ListingRestrictions.NormalizeCountries(vm.RestrictedCountries);
            existingEntry.VpnPolicy = vm.VpnPolicy;
            existingEntry.TorPolicy = vm.TorPolicy;
            existingEntry.OtherRestrictions = DirectoryManager.Data.Helpers.ListingRestrictions.CleanOther(vm.OtherRestrictions);
            existingEntry.PgpKey = vm.PgpKey?.Trim();
            // Blank stays blank once an admin cleared a date; a listing that never had one is looked up.
            existingEntry.FoundedDate = foundedDate
                ?? (existingEntry.FoundedDate is null
                    ? await this.LookupFoundedDateAsync(vm.Link, vm.Link2, vm.Link3, vm.SourceCodeLink)
                    : null);
            existingEntry.ReviewsDisabled = vm.ReviewsDisabled;
            existingEntry.RequireReviewVerificationDetails = vm.RequireReviewVerificationDetails;

            existingEntry.AdminNotes = string.IsNullOrWhiteSpace(vm.AdminNotes) ? null : vm.AdminNotes.Trim();
            await this.directoryEntryRepository.UpdateAsync(existingEntry);
            await this.directoryEntryRepository.SetAdminNotesAsync(existingEntry.DirectoryEntryId, vm.AdminNotes);
            await this.SyncAdditionalLinksAsync(id, normalizedAdditional);
            await this.SyncGuaranteesAsync(id, vm.Guarantees);
            await this.SaveContactsAsync(id, cleanContacts);
            await this.SyncTagsAsync(id, NormalizeSelectedIds(vm.SelectedTagIds), vm.NewTagsCsv);
            await this.SyncAdditionalSubcategoriesAsync(id, vm);

            this.ClearCachedItems();
            await this.staticPublish.EnqueueForEntryAsync(id, "listing edited: " + existingEntry.Name, pagesBefore);
            return this.RedirectToAction(nameof(this.Index));
        }

        [HttpGet]
        [Route("directoryentry/entryaudits/{entryId}")]
        public async Task<IActionResult> EntryAudits(int entryId)
        {
            var directoryEntry = await this.directoryEntryRepository.GetByIdAsync(entryId);
            if (directoryEntry == null)
            {
                return this.NotFound();
            }

            var audits = await this.auditRepository.GetAuditsWithSubCategoriesForEntryAsync(entryId);
            var link2Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link3Name);

            this.ViewBag.SelectedDirectoryEntry = new DirectoryEntryViewModel
            {
                CreateDate = directoryEntry.CreateDate,
                UpdateDate = directoryEntry.UpdateDate,
                DateOption = DisplayFormatting.Enums.DateDisplayOption.NotDisplayed,
                IsSponsored = false,
                Link2Name = link2Name,
                Link3Name = link3Name,
                Link = directoryEntry.Link,
                Name = directoryEntry.Name,
                DirectoryEntryKey = directoryEntry.DirectoryEntryKey,
                Email = directoryEntry.Email,
                Messenger = directoryEntry.Messenger,
                Social = directoryEntry.Social,
                Description = directoryEntry.Description,
                DirectoryEntryId = directoryEntry.DirectoryEntryId,
                DirectoryStatus = directoryEntry.DirectoryStatus,
                Link2 = directoryEntry.Link2,
                Link3 = directoryEntry.Link3,
                StreetAddress = directoryEntry.StreetAddress,
                City = directoryEntry.City,
                StateRegion = directoryEntry.StateRegion,
                PostalCode = directoryEntry.PostalCode,
                Note = directoryEntry.Note,
                Processor = directoryEntry.Processor,
                SubCategoryId = directoryEntry.SubCategoryId,
                CountryCode = directoryEntry.CountryCode,
                KycPolicy = directoryEntry.KycPolicy,
                Liquidity = directoryEntry.Liquidity,
                RateType = directoryEntry.RateType,
                SiteJavaScript = directoryEntry.SiteJavaScript,
                RestrictedCountries = directoryEntry.RestrictedCountries,
                VpnPolicy = directoryEntry.VpnPolicy,
                TorPolicy = directoryEntry.TorPolicy,
                OtherRestrictions = directoryEntry.OtherRestrictions,
                PgpKey = directoryEntry.PgpKey,
                ProofLink = directoryEntry.ProofLink,
                VideoLink = directoryEntry.VideoLink,
                SourceCodeLink = directoryEntry.SourceCodeLink,
            };

            foreach (var audit in audits)
            {
                audit.SubCategoryName = audit.SubCategory != null
                    ? CategoryFormatter.Format(audit.SubCategory.Category?.Name, audit.SubCategory.Name)
                    : "No SubCategory Assigned";
            }

            return this.View(audits);
        }

        [HttpGet("directoryentry/subcategory-trends")]
        public async Task<IActionResult> SubcategoryTrends([FromQuery] DateTime? start, [FromQuery] DateTime? end)
        {
            const string unknown = "(Unknown)";
            const int UnknownSubCatKey = -1;

            DateTime to = end ?? DateTime.UtcNow;
            DateTime from = start ?? to.AddYears(-1);

            var audits = await this.auditRepository.GetAllWithSubcategoriesAsync(from.AddYears(-5), to);

            var vmEmpty = new SubcategoryTrendsReportViewModel { Start = from, End = to };
            if (audits.Count == 0)
            {
                return this.View("SubcategoryTrends", vmEmpty);
            }

            var byEntry = audits
                .Select(a => new TimelineItem
                {
                    DirectoryEntryId = a.DirectoryEntryId,
                    Effective = a.UpdateDate ?? a.CreateDate,
                    DirectoryStatus = a.DirectoryStatus,
                    SubCategoryId = a.SubCategoryId,
                    SubCategory = a.SubCategory
                })
                .GroupBy(x => x.DirectoryEntryId)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Effective).ToList());

            static bool IsActive(DirectoryManager.Data.Enums.DirectoryStatus s) =>
                s == DirectoryManager.Data.Enums.DirectoryStatus.Admitted
                || s == DirectoryManager.Data.Enums.DirectoryStatus.Verified
                || s == DirectoryManager.Data.Enums.DirectoryStatus.Questionable
                || s == DirectoryManager.Data.Enums.DirectoryStatus.Scam;

            (int? subCatId, string name, bool active) StateAt(DateTime t, List<TimelineItem> timeline)
            {
                var rec = timeline.LastOrDefault(r => r.Effective <= t);
                if (rec is null)
                {
                    return (null, unknown, false);
                }

                string scName = rec.SubCategory is null
                    ? unknown
                    : CategoryFormatter.Format(rec.SubCategory.Category?.Name ?? unknown, rec.SubCategory.Name ?? unknown);

                return (rec.SubCategoryId, scName, IsActive(rec.DirectoryStatus));
            }

            var startCounts = new Dictionary<int, (string name, int count)>();
            var endCounts = new Dictionary<int, (string name, int count)>();

            foreach (var kvp in byEntry)
            {
                var timeline = kvp.Value;

                var (sid, sname, sactive) = StateAt(from, timeline);
                if (sactive)
                {
                    var sKey = sid ?? UnknownSubCatKey;
                    startCounts[sKey] = startCounts.TryGetValue(sKey, out var s)
                        ? (s.name, s.count + 1)
                        : (sname, 1);
                }

                var (eid, ename, eactive) = StateAt(to, timeline);
                if (eactive)
                {
                    var eKey = eid ?? UnknownSubCatKey;
                    endCounts[eKey] = endCounts.TryGetValue(eKey, out var e)
                        ? (e.name, e.count + 1)
                        : (ename, 1);
                }
            }

            var allIds = new HashSet<int>(startCounts.Keys.Concat(endCounts.Keys));

            var trends = allIds.Select(key =>
            {
                var s = startCounts.TryGetValue(key, out var sv) ? sv : (name: unknown, count: 0);
                var e = endCounts.TryGetValue(key, out var ev) ? ev : (name: s.name, count: 0);

                return new SubcategoryTrendItem
                {
                    SubCategoryId = key == UnknownSubCatKey ? (int?)null : key,
                    SubCategoryName = string.IsNullOrWhiteSpace(e.name) ? s.name : e.name,
                    StartCount = s.count,
                    EndCount = e.count
                };
            }).ToList();

            const int countToTake = 100;

            var vm = new SubcategoryTrendsReportViewModel
            {
                Start = from,
                End = to,
                TopGrowth = trends
                    .OrderByDescending(t => t.PercentChange)
                    .ThenByDescending(t => t.Delta)
                    .Take(countToTake)
                    .ToList(),
                TopDecline = trends
                    .OrderBy(t => t.PercentChange)
                    .ThenBy(t => t.Delta)
                    .Take(countToTake)
                    .ToList()
            };

            return this.View("SubcategoryTrends", vm);
        }

        [AllowAnonymous]
        [HttpGet("site/{directoryEntryKey}")]
        [HttpGet("site/{directoryEntryKey}/page/{page:int}")]
        public async Task<IActionResult> DirectoryEntryView(
            string directoryEntryKey,
            int page = 1,
            CancellationToken ct = default)
        {
            int requestedPage = page < 1 ? 1 : page;

            if (requestedPage == 1 && this.RouteData.Values.ContainsKey("page"))
            {
                return this.RedirectPermanent($"/site/{directoryEntryKey}");
            }

            var entry = await this.GetEntryOr404Async(directoryEntryKey);
            if (entry == null)
            {
                return this.NotFound();
            }

            var (link2Name, link3Name) = await this.GetLinkLabelsAsync();
            var (tagNames, tagDict) = await this.GetTagsAsync(entry.DirectoryEntryId);
            var additionalLinkUrls = await this.GetAdditionalLinkUrlsAsync(entry.DirectoryEntryId, ct);
            var guaranteeRows = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct);
            var guarantees = guaranteeRows
                .Select(g => new DirectoryManager.Data.Models.GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                .ToList();
            bool isSponsor = await this.IsEntrySponsoredAsync(entry.DirectoryEntryId);
            DateTime? sponsorSince = isSponsor
                ? await this.sponsoredListingRepository.GetSponsorSinceDateAsync(entry.DirectoryEntryId)
                : null;

            var (reviewsVm, effectivePage) = await this.BuildReviewsVmAsync(entry, requestedPage, ct);

            if (effectivePage != requestedPage)
            {
                return effectivePage == 1
                    ? this.RedirectPermanent($"/site/{directoryEntryKey}")
                    : this.RedirectPermanent($"/site/{directoryEntryKey}/page/{effectivePage}");
            }

            await this.SetCanonicalAsync(directoryEntryKey, effectivePage);

            this.ViewBag.ReviewsVm = reviewsVm;

            var model = this.BuildDirectoryEntryViewModel(
                entry, link2Name, link3Name, tagNames, tagDict, isSponsor, sponsorSince, additionalLinkUrls, guarantees);
            model.Contacts = (await this.ContactRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct))
                .Select(c => new ContactItem { Type = c.ContactType, Value = c.Value, Label = c.Label })
                .ToList();

            await this.SetCategoryContextViewBagAsync(entry.SubCategoryId);
            var additionalSubcategories = await this.additionalSubcategoryRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId);
            this.ViewBag.AdditionalSubcategories = additionalSubcategories;
            this.ViewBag.FeaturedIn = isSponsor
                ? new List<FeaturedSpot>()
                : await this.GetFeaturedSpotsAsync(entry, additionalSubcategories.Select(a => a.SubCategoryId));

            await this.SetMetaDescriptionAsync(entry, reviewsVm, link2Name, link3Name);
            await this.SetProcessorLinksAsync(entry);

            return this.View("DirectoryEntryView", model);
        }

        // -------------------------------------------------------------------------
        // Private Static Methods
        // -------------------------------------------------------------------------
        private static HashSet<int> NormalizeSelectedIds(IEnumerable<int>? ids)
        {
            return (ids ?? Enumerable.Empty<int>())
                .Where(x => x > 0)
                .Distinct()
                .ToHashSet();
        }

        private static List<string> NormalizeAdditionalLinks(
            IEnumerable<string>? links,
            int max = IntegerConstants.MaxAdditionalLinks)
        {
            return (links ?? Enumerable.Empty<string>())
                .Select(x => (x ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(UrlHelper.ToStoredUrl) // the edit form shows Russian etc. decoded; store it encoded as before
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .ToList();
        }

        // Same rule as the public form: sellers don't say "XMR accepted" (every listing does).
        private async Task RejectMoneroAcceptedFillerAsync(int subCategoryId, string? description)
        {
            if (subCategoryId <= 0 || !DirectoryManager.Data.Helpers.ListingText.SaysMoneroAccepted(description))
            {
                return;
            }

            var sub = await this.subCategoryRepository.GetByIdAsync(subCategoryId);
            if (sub?.Category is { } cat && DirectoryManager.Data.Helpers.ListingText.SellerCategoryKeys.Contains(cat.CategoryKey))
            {
                this.ModelState.AddModelError(
                    nameof(DirectoryEntryEditViewModel.Description),
                    "Leave out that the business accepts Monero: every listing on this site does.");
            }
        }

        private async Task<DateOnly?> LookupFoundedDateAsync(params string?[] links)
        {
            if (this.foundedDateLookup is null)
            {
                return null;
            }

            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                return (await this.foundedDateLookup.LookupAsync(links, budget.Token))?.Date;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryParseFoundedDate(
            DirectoryEntryEditViewModel vm,
            out DateOnly? foundedDate,
            out string? error)
        {
            foundedDate = null;
            error = null;

            var yRaw = (vm.FoundedYear ?? string.Empty).Trim();
            var mRaw = (vm.FoundedMonth ?? string.Empty).Trim();
            var dRaw = (vm.FoundedDay ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(yRaw) &&
                string.IsNullOrWhiteSpace(mRaw) &&
                string.IsNullOrWhiteSpace(dRaw))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(yRaw) ||
                string.IsNullOrWhiteSpace(mRaw) ||
                string.IsNullOrWhiteSpace(dRaw))
            {
                error = "FoundedDate requires Year, Month, and Day (YYYY MM DD).";
                return false;
            }

            if (!int.TryParse(yRaw, out var y) ||
                !int.TryParse(mRaw, out var m) ||
                !int.TryParse(dRaw, out var d))
            {
                error = "FoundedDate must be numeric (YYYY MM DD).";
                return false;
            }

            if (y < 1000 || y > DateTime.UtcNow.Year + 1)
            {
                error = "Founded year looks invalid.";
                return false;
            }

            try
            {
                foundedDate = new DateOnly(y, m, d);
                return true;
            }
            catch
            {
                error = "FoundedDate is not a real calendar date.";
                return false;
            }
        }

        private static string BuildLocationHtml(
            string? locationRaw,
            string? countryCode,
            IUrlResolutionService urlResolver)
        {
            var location = locationRaw?.Trim();
            var ccRaw = countryCode?.Trim();

            string flagHtml = string.Empty;
            if (!string.IsNullOrWhiteSpace(ccRaw))
            {
                var ccLower = ccRaw.ToLowerInvariant();
                var countryNameForAlt = CountryHelper.GetCountryName(ccRaw) ?? string.Empty;
                var altTitle = string.IsNullOrWhiteSpace(countryNameForAlt)
                    ? $"Flag ({ccRaw})"
                    : $"Flag of {countryNameForAlt} ({ccRaw.ToUpperInvariant()})";

                // CSS sprite: one image for all flags, positioned by the .flag-xx class.
                flagHtml =
                    $"<span class=\"country-flag me-2 flag flag-{WebUtility.HtmlEncode(ccLower)}\" " +
                    $"role=\"img\" " +
                    $"aria-label=\"{WebUtility.HtmlEncode(altTitle)}\" " +
                    $"title=\"{WebUtility.HtmlEncode(countryNameForAlt)}\"></span> ";
            }

            string? countryName = null;
            string? anchorHtml = null;

            if (!string.IsNullOrWhiteSpace(ccRaw))
            {
                countryName = CountryHelper.GetCountryName(ccRaw);
                if (!string.IsNullOrWhiteSpace(countryName))
                {
                    var slug = StringHelpers.UrlKey(countryName);
                    var href = urlResolver.ResolveToRoot($"/countries/{slug}");
                    anchorHtml = $"<a class=\"no-app-link\" href=\"{href}\">{WebUtility.HtmlEncode(countryName)}</a>";
                }
            }

            if (string.IsNullOrWhiteSpace(location) && string.IsNullOrWhiteSpace(countryName))
            {
                return flagHtml;
            }

            if (string.IsNullOrWhiteSpace(countryName) || string.IsNullOrWhiteSpace(anchorHtml))
            {
                return $"{flagHtml}{WebUtility.HtmlEncode(location ?? string.Empty)}";
            }

            if (!string.IsNullOrWhiteSpace(location))
            {
                var pattern = $@"(?i)(?<sep>,\s*|\s*)\b{Regex.Escape(countryName!)}\b\s*$";
                var match = Regex.Match(location!, pattern);

                if (match.Success)
                {
                    var before = location!.Substring(0, match.Index);
                    var sep = match.Groups["sep"].Value;
                    return $"{flagHtml}{WebUtility.HtmlEncode(before)}{WebUtility.HtmlEncode(sep)}{anchorHtml}";
                }

                var left = location!.TrimEnd();
                left += left.EndsWith(",", StringComparison.Ordinal) ? " " : ", ";

                return $"{flagHtml}{WebUtility.HtmlEncode(left)}{anchorHtml}";
            }

            return $"{flagHtml}{anchorHtml}";
        }

        // -------------------------------------------------------------------------
        // Private Instance Methods
        // -------------------------------------------------------------------------
        private async Task LoadLists()
        {
            await this.LoadSubCategories();
            await this.PopulateCountryDropDownList();
        }

        // Additional subcategories: links must be valid http(s) URLs; the main subcategory and
        // duplicates are rejected so the admin sees why a slot didn't save.
        // Every link must be different (the proof link and the source code link may equal the main link).
        private void ValidateUniqueLinks(DirectoryEntryEditViewModel vm, IReadOnlyList<string> additional)
        {
            var fields = new List<(string, string, string?)>
            {
                (nameof(vm.Link), "Link", vm.Link),
                (nameof(vm.Link2), "Link 2", vm.Link2),
                (nameof(vm.Link3), "Link 3", vm.Link3),
                (nameof(vm.ProofLink), "The proof link", vm.ProofLink),
                (nameof(vm.VideoLink), "The video link", vm.VideoLink),
                (nameof(vm.SourceCodeLink), "The source code link", vm.SourceCodeLink),
                (nameof(vm.Social), "Social", vm.Social),
                (nameof(vm.Messenger), "Messenger", vm.Messenger),
            };
            for (int i = 0; i < additional.Count; i++)
            {
                fields.Add((string.Empty, $"Additional link {i + 1}", additional[i]));
            }

            foreach (var (field, message) in DirectoryManager.Utilities.Helpers.LinkUniqueness.FindDuplicates(fields))
            {
                this.ModelState.AddModelError(field, message);
            }
        }

        private void ValidateAdditionalSubcategories(DirectoryEntryEditViewModel vm)
        {
            var rows = vm.AdditionalSubcategories ?? new List<AdditionalSubcategoryInput>();
            var seen = new HashSet<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.SubCategoryId <= 0)
                {
                    continue;
                }

                if (r.SubCategoryId == vm.SubCategoryId)
                {
                    this.ModelState.AddModelError(string.Empty, $"Additional subcategory {i + 1} is the same as the main subcategory.");
                }
                else if (!seen.Add(r.SubCategoryId))
                {
                    this.ModelState.AddModelError(string.Empty, $"Additional subcategory {i + 1} is listed twice.");
                }

                foreach (var link in r.Links().Where(l => !string.IsNullOrWhiteSpace(l)))
                {
                    if (!UrlHelper.IsValidUrl(link!.Trim()))
                    {
                        this.ModelState.AddModelError(string.Empty, $"Additional subcategory {i + 1}: \"{link}\" is not a valid URL.");
                    }
                }
            }

            if (rows.Count(r => r.SubCategoryId > 0) > DirectoryManager.Common.Constants.IntegerConstants.MaxAdditionalSubcategories)
            {
                this.ModelState.AddModelError(string.Empty, $"A listing can have at most {DirectoryManager.Common.Constants.IntegerConstants.MaxAdditionalSubcategories} additional subcategories.");
            }
        }

        private Task SyncAdditionalSubcategoriesAsync(int entryId, DirectoryEntryEditViewModel vm)
        {
            var rows = (vm.AdditionalSubcategories ?? new List<AdditionalSubcategoryInput>())
                .Where(r => r.SubCategoryId > 0)
                .Select(r => new DirectoryEntryAdditionalSubcategory
                {
                    SubCategoryId = r.SubCategoryId,
                    Name = r.Name,
                    Link = r.Link,
                    LinkA = r.LinkA,
                    Link2 = r.Link2,
                    Link2A = r.Link2A,
                    Link3 = r.Link3,
                    Link3A = r.Link3A,
                    Description = r.Description,
                });

            return this.additionalSubcategoryRepo.SyncAsync(entryId, vm.SubCategoryId, rows);
        }

        private async Task LoadSubCategories()
        {
            var subCategories = (await this.subCategoryRepository.GetAllDtoAsync())
                .OrderBy(sc => sc.CategoryName)
                .ThenBy(sc => sc.Name)
                .Select(sc => new
                {
                    sc.SubcategoryId,
                    DisplayName = CategoryFormatter.Format(sc.CategoryName, sc.Name)
                })
                .ToList();

            subCategories.Insert(0, new { SubcategoryId = 0, DisplayName = Constants.StringConstants.SelectACategory });

            this.ViewBag.SubCategories = subCategories;
        }

        private async Task PopulateCountryDropDownList(object? selectedId = null)
        {
            var countries = CountryHelper.GetCountries()
                .OrderBy(x => x.Value)
                .ToDictionary<string, string>();

            var list = countries
                .Select(c => new SelectListItem { Value = c.Key, Text = c.Value })
                .ToList();

            list.Insert(0, new SelectListItem { Value = "", Text = StringConstants.SelectText });

            this.ViewBag.CountryCode = new SelectList(list, "Value", "Text", selectedId);

            await Task.CompletedTask;
        }

        private async Task LoadTagCheckboxesAsync(HashSet<int>? selectedIds = null)
        {
            var allTags = await this.tagRepo.ListAllAsync();

            this.ViewBag.AllTags = allTags
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new TagOptionVm { TagId = t.TagId, Name = t.Name })
                .ToList();

            this.ViewBag.SelectedTagIds = selectedIds ?? new HashSet<int>();
        }

        private async Task SyncAdditionalLinksAsync(
            int directoryEntryId,
            List<string> normalizedLinks,
            CancellationToken ct = default)
        {
            await this.additionalLinkRepo.DeleteByDirectoryEntryIdAsync(directoryEntryId, ct);

            for (int i = 0; i < normalizedLinks.Count; i++)
            {
                await this.additionalLinkRepo.CreateAsync(
                    new AdditionalLink
                    {
                        DirectoryEntryId = directoryEntryId,
                        Link = normalizedLinks[i],
                        SortOrder = i + 1
                    },
                    ct);
            }
        }

        private IDirectoryEntryContactRepository ContactRepo =>
            this.HttpContext.RequestServices.GetRequiredService<IDirectoryEntryContactRepository>();

        // Contact methods: cleans the form rows and reports any bad row on the form.
        private List<ContactItem> ValidateContacts(List<ContactItem>? rows)
        {
            var cleaned = DirectoryManager.Data.Helpers.ContactMethodHelper.Clean(rows, out var problems);
            foreach (var (row, error) in problems)
            {
                this.ModelState.AddModelError($"Contacts[{row}].Value", error);
            }

            return cleaned;
        }

        private Task SaveContactsAsync(int directoryEntryId, List<ContactItem> contacts) =>
            this.ContactRepo.ReplaceAsync(directoryEntryId, contacts, this.userManager.GetUserId(this.User) ?? string.Empty);

        // Deposit guarantees: delete-all then recreate, mirroring SyncAdditionalLinksAsync.
        private async Task SyncGuaranteesAsync(
            int directoryEntryId,
            List<GuaranteeItem>? guarantees,
            CancellationToken ct = default)
        {
            await this.guaranteeRepo.DeleteByDirectoryEntryIdAsync(directoryEntryId, ct);

            var normalized = NormalizeGuarantees(guarantees);
            if (normalized.Count == 0)
            {
                return;
            }

            var userId = this.userManager.GetUserId(this.User) ?? string.Empty;
            var rows = normalized
                .Select((g, i) => new DirectoryEntryGuarantee
                {
                    DirectoryEntryId = directoryEntryId,
                    SortOrder = i + 1,
                    Link = g.Link ?? string.Empty,
                    Amount = g.Amount.GetValueOrDefault(),
                    Currency = g.Currency,
                    CreatedByUserId = userId,
                    CreateDate = DateTime.UtcNow,
                })
                .ToList();

            await this.guaranteeRepo.CreateManyAsync(rows, ct);
        }

        // Cleaned, capped guarantee list: a row is kept only if it has both a link and a positive amount.
        private static List<GuaranteeItem> NormalizeGuarantees(IEnumerable<GuaranteeItem>? guarantees)
        {
            return (guarantees ?? Enumerable.Empty<GuaranteeItem>())
                .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Link) && g.Amount > 0)
                .Select(g => new GuaranteeItem { Link = (g.Link ?? string.Empty).Trim(), Amount = g.Amount, Currency = g.Currency })
                .Take(IntegerConstants.MaxGuarantees)
                .ToList();
        }

        // Prefill list for the edit form: filled rows first, padded to MaxGuarantees with blanks.
        private static List<GuaranteeItem> BuildGuaranteeFormList(IEnumerable<DirectoryEntryGuarantee>? rows)
        {
            var list = (rows ?? Enumerable.Empty<DirectoryEntryGuarantee>())
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.DirectoryEntryGuaranteeId)
                .Select(x => new GuaranteeItem { Link = x.Link, Amount = x.Amount, Currency = x.Currency })
                .Take(IntegerConstants.MaxGuarantees)
                .ToList();

            while (list.Count < IntegerConstants.MaxGuarantees)
            {
                list.Add(new GuaranteeItem());
            }

            return list;
        }

        private async Task AssignTagsAsync(int entryId, HashSet<int> selectedIds, string? newTagsCsv)
        {
            foreach (var tagId in selectedIds)
            {
                await this.entryTagRepo.AssignTagAsync(entryId, tagId);
            }

            await this.CreateAndAssignNewTagsAsync(entryId, newTagsCsv);
        }

        private async Task SyncTagsAsync(int entryId, HashSet<int> newSelected, string? newTagsCsv)
        {
            var current = await this.entryTagRepo.GetTagsForEntryAsync(entryId);
            var currentIds = current.Select(t => t.TagId).ToHashSet();

            foreach (var tagId in currentIds.Where(x => !newSelected.Contains(x)))
            {
                await this.entryTagRepo.RemoveTagAsync(entryId, tagId);
            }

            foreach (var tagId in newSelected.Where(x => !currentIds.Contains(x)))
            {
                await this.entryTagRepo.AssignTagAsync(entryId, tagId);
            }

            await this.CreateAndAssignNewTagsAsync(entryId, newTagsCsv);
        }

        private async Task CreateAndAssignNewTagsAsync(int entryId, string? newTagsCsv)
        {
            if (string.IsNullOrWhiteSpace(newTagsCsv))
            {
                return;
            }

            var newNames = newTagsCsv
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var name in newNames)
            {
                var normalizedName = FormattingHelper.NormalizeTagName(name);
                var tag = await this.tagRepo.GetByKeyAsync(normalizedName.UrlKey())
                          ?? await this.tagRepo.CreateAsync(normalizedName);

                await this.entryTagRepo.AssignTagAsync(entryId, tag.TagId);
            }
        }

        private async Task<List<string>> GetAdditionalLinkUrlsAsync(int directoryEntryId, CancellationToken ct)
        {
            var additionalLinks = await this.additionalLinkRepo.GetByDirectoryEntryIdAsync(directoryEntryId, ct);

            return (additionalLinks ?? new List<AdditionalLink>())
                .OrderBy(x => x.SortOrder)
                .Select(x => x.Link)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private async Task<bool> IsEntrySponsoredAsync(int directoryEntryId)
        {
            var sponsors = await this.GetAllSponsorsCachedAsync();
            return sponsors.Any(s => s.DirectoryEntryId == directoryEntryId);
        }

        private async Task<List<SponsoredListing>> GetAllSponsorsCachedAsync()
        {
            return await this.cache.GetOrCreateAsync(
                StringConstants.CacheKeyAllActiveSponsors,
                async cacheEntry =>
                {
                    cacheEntry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
                    var sponsors = await this.sponsoredListingRepository.GetAllActiveSponsorsAsync();
                    return sponsors?.ToList() ?? new List<SponsoredListing>();
                }) ?? new List<SponsoredListing>();
        }

        private async Task<IReadOnlyDictionary<string, int>> GetAuthorPostCountsCachedAsync(CancellationToken ct)
        {
            return await this.cache.GetOrCreateAsync(
                StringConstants.CacheKeyAuthorPostCounts,
                async cacheEntry =>
                {
                    cacheEntry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6);

                    var reviewCounts = await this.reviewRepository.GetApprovedReviewCountsByAuthorAsync(ct);
                    var replyCounts = await this.reviewCommentRepository.GetApprovedReplyCountsByAuthorAsync(ct);

                    var merged = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                    foreach (var kv in reviewCounts.Where(kv => !string.IsNullOrWhiteSpace(kv.Key)))
                    {
                        merged[kv.Key] = kv.Value;
                    }

                    foreach (var kv in replyCounts.Where(kv => !string.IsNullOrWhiteSpace(kv.Key)))
                    {
                        merged[kv.Key] = merged.TryGetValue(kv.Key, out var cur)
                            ? cur + kv.Value
                            : kv.Value;
                    }

                    // The directory's own key has more than one fingerprint (the primary key plus its
                    // signing subkey), and a post is stored under whichever one signed it. Count the
                    // Moderator as ONE author: every fingerprint of the site key shows the same total.
                    MergeKeyFingerprints(merged, await this.cacheService.GetSnippetAsync(SiteConfigSetting.PgpKey));

                    return (IReadOnlyDictionary<string, int>)merged;
                }) ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gives every fingerprint of one PGP key (primary and subkeys) the same post count: the sum
        /// of the posts stored under any of them.
        /// </summary>
        internal static void MergeKeyFingerprints(Dictionary<string, int> counts, string? armoredKey)
        {
            if (string.IsNullOrWhiteSpace(armoredKey))
            {
                return;
            }

            var keyFps = PgpFingerprintTools.GetAllFingerprints(armoredKey);
            if (keyFps == null || keyFps.Count < 2)
            {
                return;
            }

            var stored = counts.Keys
                .Where(k => keyFps.Any(fp => PgpFingerprintTools.Matches(PgpFingerprintTools.Normalize(k), fp)))
                .ToList();
            if (stored.Count == 0)
            {
                return;
            }

            var total = stored.Sum(k => counts[k]);
            foreach (var k in stored)
            {
                counts[k] = total;
            }
        }

        private async Task<DirectoryEntry?> GetEntryOr404Async(string directoryEntryKey)
        {
            var entry = await this.directoryEntryRepository.GetByKey(directoryEntryKey);

            return entry == null || entry.DirectoryStatus == DirectoryStatus.Removed
                ? null
                : entry;
        }

        private async Task<(string link2Name, string link3Name)> GetLinkLabelsAsync()
        {
            var link2Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link3Name);
            return (link2Name, link3Name);
        }

        private async Task<(List<string> tagNames, Dictionary<string, string> tagDictionary)> GetTagsAsync(
            int directoryEntryId)
        {
            var entryTagIds = (await this.entryTagRepo.GetTagsForEntryAsync(directoryEntryId))
                .Select(t => t.TagId)
                .Distinct()
                .ToHashSet();

            if (entryTagIds.Count == 0)
            {
                return (new List<string>(), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            }

            var allTags = await this.tagRepo.ListAllAsync();
            var tagEntities = allTags.Where(t => entryTagIds.Contains(t.TagId)).ToList();

            var tagNames = tagEntities
                .Select(t => t.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var tagDictionary = tagEntities
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(t => t.Key, t => t.Name, StringComparer.OrdinalIgnoreCase);

            return (tagNames, tagDictionary);
        }

        private async Task SetMetaDescriptionAsync(
            DirectoryEntry entry,
            EntryReviewsBlockViewModel reviewsVm,
            string link2Name,
            string link3Name)
        {
            var subcategoryName = this.ViewBag.SubCategoryName as string;
            var currency = await this.cacheService.GetSnippetAsync(SiteConfigSetting.DirectoryCurrencyName);

            this.PageMeta().MetaDescription = SeoDescriptionBuilder.ForListing(new ListingDescriptionFacts
            {
                Name = entry.Name,
                SubcategoryName = subcategoryName,
                CurrencyName = currency,
                Status = entry.DirectoryStatus,
                KycPolicy = entry.KycPolicy,
                Liquidity = entry.Liquidity,
                AverageRating = reviewsVm.AverageRating,
                ReviewCount = reviewsVm.ReviewCount,
                HasLink2 = !string.IsNullOrWhiteSpace(entry.Link2),
                HasLink3 = !string.IsNullOrWhiteSpace(entry.Link3),
                Link2Name = link2Name,
                Link3Name = link3Name,
                Description = entry.Description,
            });
        }

        private async Task SetCanonicalAsync(string directoryEntryKey, int page)
        {
            var canonicalDomain = await this.cacheService.GetSnippetAsync(SiteConfigSetting.CanonicalDomain);

            string path = page <= 1
                ? UrlBuilder.ListingPath(directoryEntryKey)
                : $"{UrlBuilder.ListingPath(directoryEntryKey)}/page/{page}";

            this.PageMeta().CanonicalUrl = UrlBuilder.CombineUrl(canonicalDomain, path);
        }

        private async Task SetCategoryContextViewBagAsync(int subCategoryId)
        {
            var subcategory = await this.subCategoryRepository.GetByIdAsync(subCategoryId);
            var category = await this.categoryRepository.GetByIdAsync(subcategory.CategoryId);

            this.ViewBag.CategoryName = category.Name;
            this.ViewBag.SubCategoryName = subcategory.Name;
            this.ViewBag.CategoryKey = category.CategoryKey;
            this.ViewBag.SubCategoryKey = subcategory.SubCategoryKey;
        }

        /// <summary>
        /// The category and subcategory pages where this listing is currently showing as the
        /// admin-picked Featured listing: picked there, still Admitted/Verified, listed there (main or
        /// additional subcategory), and no paid sponsor holds that spot (a paid sponsor hides the pick).
        /// </summary>
        private async Task<List<FeaturedSpot>> GetFeaturedSpotsAsync(DirectoryEntry entry, IEnumerable<int> additionalSubcategoryIds)
        {
            var spots = new List<FeaturedSpot>();
            if (!DirectoryManager.Data.Helpers.FeaturedListingRules.IsFeaturable(entry.DirectoryStatus))
            {
                return spots;
            }

            var subcategories = (await this.subCategoryRepository.GetAllActiveSubCategoriesAsync()).Where(s => s.IsEnabled).ToList();
            var categories = (await this.categoryRepository.GetActiveCategoriesAsync()).Where(c => c.IsEnabled).ToDictionary(c => c.CategoryId);
            var mySubIds = additionalSubcategoryIds.Append(entry.SubCategoryId).ToHashSet();
            var myCategoryIds = subcategories.Where(s => mySubIds.Contains(s.SubCategoryId)).Select(s => s.CategoryId).ToHashSet();

            var featuredCategories = categories.Values.Where(c => c.FeaturedDirectoryEntryId == entry.DirectoryEntryId && myCategoryIds.Contains(c.CategoryId)).ToList();
            var featuredSubs = subcategories.Where(s => s.FeaturedDirectoryEntryId == entry.DirectoryEntryId && mySubIds.Contains(s.SubCategoryId)).ToList();
            if (featuredCategories.Count == 0 && featuredSubs.Count == 0)
            {
                return spots;
            }

            if (featuredCategories.Count > 0)
            {
                var paidCategoryIds = (await this.sponsoredListingRepository.GetActiveSponsorsByTypeAsync(SponsorshipType.CategorySponsor))
                    .Select(s => s.CategoryId ?? s.DirectoryEntry?.SubCategory?.CategoryId ?? 0).ToHashSet();
                spots.AddRange(featuredCategories
                    .Where(c => !paidCategoryIds.Contains(c.CategoryId))
                    .OrderBy(c => c.Name)
                    .Select(c => new FeaturedSpot(c.Name, "/" + c.CategoryKey)));
            }

            if (featuredSubs.Count > 0)
            {
                var paidSubIds = (await this.sponsoredListingRepository.GetActiveSponsorsByTypeAsync(SponsorshipType.SubcategorySponsor))
                    .Select(s => s.SubCategoryId ?? s.DirectoryEntry?.SubCategoryId ?? 0).ToHashSet();
                spots.AddRange(featuredSubs
                    .Where(s => !paidSubIds.Contains(s.SubCategoryId) && categories.ContainsKey(s.CategoryId))
                    .OrderBy(s => s.Name)
                    .Select(s => new FeaturedSpot(s.Name, $"/{categories[s.CategoryId].CategoryKey}/{s.SubCategoryKey}")));
            }

            return spots;
        }

        private DirectoryEntryViewModel BuildDirectoryEntryViewModel(
            DirectoryEntry entry,
            string link2Name,
            string link3Name,
            List<string> tagNames,
            Dictionary<string, string> tagDictionary,
            bool isSponsor,
            DateTime? sponsorSinceUtc,
            List<string> additionalLinks,
            List<DirectoryManager.Data.Models.GuaranteeItem> guarantees)
        {
            return new DirectoryEntryViewModel
            {
                DirectoryEntryId = entry.DirectoryEntryId,
                Name = entry.Name,
                DirectoryEntryKey = entry.DirectoryEntryKey,
                Link = entry.Link,
                LinkA = entry.LinkA,
                Link2 = entry.Link2,
                Link2A = entry.Link2A,
                Link3 = entry.Link3,
                Link3A = entry.Link3A,
                DirectoryStatus = entry.DirectoryStatus,
                DirectoryBadge = entry.DirectoryBadge,
                Description = entry.Description,
                StreetAddress = entry.StreetAddress,
                City = entry.City,
                StateRegion = entry.StateRegion,
                PostalCode = entry.PostalCode,
                Processor = entry.Processor,
                Note = entry.Note,
                Email = entry.Email,
                Messenger = entry.Messenger,
                Social = entry.Social,
                SubCategory = entry.SubCategory,
                SubCategoryId = entry.SubCategoryId,
                UpdateDate = entry.UpdateDate,
                CreateDate = entry.CreateDate,
                Link2Name = link2Name,
                Link3Name = link3Name,
                Tags = tagNames,
                TagsAndKeys = tagDictionary,
                AdditionalLinks = additionalLinks ?? new List<string>(),
                CountryCode = entry.CountryCode,
                KycPolicy = entry.KycPolicy,
                Liquidity = entry.Liquidity,
                RateType = entry.RateType,
                SiteJavaScript = entry.SiteJavaScript,
                Cloudflare = entry.Cloudflare,
                CloudflareCheckedUtc = entry.CloudflareCheckedUtc,
                RestrictedCountries = entry.RestrictedCountries,
                VpnPolicy = entry.VpnPolicy,
                TorPolicy = entry.TorPolicy,
                OtherRestrictions = entry.OtherRestrictions,
                Guarantees = guarantees ?? new List<DirectoryManager.Data.Models.GuaranteeItem>(),
                IsSponsored = isSponsor,
                SponsorSinceUtc = sponsorSinceUtc,
                PgpKey = entry.PgpKey,
                ProofLink = entry.ProofLink,
                VideoLink = entry.VideoLink,
                SourceCodeLink = entry.SourceCodeLink,
                FoundedDate = entry.FoundedDate,
                FormattedLocation = BuildLocationHtml(DirectoryManager.Data.Helpers.PostalAddress.Format(entry.StreetAddress, entry.City, entry.StateRegion, entry.PostalCode), entry.CountryCode, this.urlResolver)
            };
        }

        private async Task<(EntryReviewsBlockViewModel Vm, int EffectivePage)> BuildReviewsVmAsync(
            DirectoryEntry entry,
            int requestedPage,
            CancellationToken ct)
        {
            int totalReviews = await this.reviewRepository.CountApprovedForEntryAsync(entry.DirectoryEntryId, ct);

            var officialReviews = await this.reviewRepository.ListOfficialForEntryAsync(entry.DirectoryEntryId, ct);
            this.ApplyOwnerDisplayNames(entry, officialReviews);

            bool hasAnyRating = totalReviews > 0 || officialReviews.Count > 0;

            var (c1, c2, c3, c4, c5) = hasAnyRating
                ? await this.reviewRepository.GetApprovedRatingCountsForEntryAsync(entry.DirectoryEntryId, ct)
                : (0, 0, 0, 0, 0);

            int totalPages = Math.Max(1, (int)Math.Ceiling(totalReviews / (double)IntegerConstants.ReviewsPageSize));
            int page = Math.Clamp(requestedPage, 1, totalPages);

            var reviews = await this.reviewRepository.ListApprovedForEntryAsync(
                entry.DirectoryEntryId,
                page: page,
                pageSize: IntegerConstants.ReviewsPageSize,
                ct) ?? new List<DirectoryEntryReview>();

            this.ApplyOwnerDisplayNames(entry, reviews);

            // Load replies for BOTH the paged crowd reviews AND the pinned official
            // reviews, so official reviews can be replied to and display their replies.
            var reviewIds = reviews.Select(r => r.DirectoryEntryReviewId)
                .Concat(officialReviews.Select(o => o.DirectoryEntryReviewId))
                .Distinct()
                .ToList();

            var allReplies = reviewIds.Count == 0
                ? new List<DirectoryEntryReviewComment>()
                : await this.reviewCommentRepository.Query()
                    .Where(c =>
                        reviewIds.Contains(c.DirectoryEntryReviewId) &&
                        c.ModerationStatus == ReviewModerationStatus.Approved)
                    .OrderBy(c => c.CreateDate)
                    .ThenBy(c => c.DirectoryEntryReviewCommentId)
                    .ToListAsync(ct);

            this.ApplyOwnerDisplayNamesToReplies(entry, allReplies);

            // Mark replies signed with the directory's OWN PGP key as official "Moderator" responses.
            var sitePgpKey = await this.cacheService.GetSnippetAsync(SiteConfigSetting.PgpKey);
            ApplyModeratorFlagToReplies(sitePgpKey, allReplies);

            var repliesLookup = allReplies
                .GroupBy(x => x.DirectoryEntryReviewId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var avg = hasAnyRating
                ? await this.reviewRepository.AverageRatingForEntryApprovedAsync(entry.DirectoryEntryId, ct)
                : null;

            var authorCounts = await this.GetAuthorPostCountsCachedAsync(ct);
            var verifiedOrders = (await this.reviewRepository.GetRatingSummariesAsync(new[] { entry.DirectoryEntryId }))
                .TryGetValue(entry.DirectoryEntryId, out var vsum) ? vsum.VerifiedOrderCount : 0;

            var (amountCount, amountAvg) = DirectoryManager.Data.Helpers.VerifiedOrderAmounts.Summarize(
                await this.reviewRepository.GetVerifiedOrderAmountBandsAsync(entry.DirectoryEntryId, ct));

            var vm = new EntryReviewsBlockViewModel
            {
                VerifiedOrderCount = verifiedOrders,
                VerifiedOrderAmountCount = amountCount,
                VerifiedOrderAverageUsd = amountAvg,
                IsExchange = string.Equals(entry.SubCategory?.Category?.CategoryKey, "exchanges", StringComparison.OrdinalIgnoreCase),
                DirectoryEntryId = entry.DirectoryEntryId,
                DirectoryEntryKey = entry.DirectoryEntryKey,
                DirectoryEntryName = entry.Name,
                ListingLink = entry.Link,
                Reviews = reviews,
                OfficialReviews = officialReviews,
                RepliesByReviewId = repliesLookup,
                ReviewCount = totalReviews + officialReviews.Count,
                AverageRating = avg,
                Rating1Count = c1,
                Rating2Count = c2,
                Rating3Count = c3,
                Rating4Count = c4,
                Rating5Count = c5,
                CurrentPage = page,
                TotalPages = totalPages,
                PageSize = IntegerConstants.ReviewsPageSize,
                AuthorPostCountsByFingerprint = authorCounts,
                ReviewsDisabled = entry.ReviewsDisabled,
                ShowRequestVerification = entry.DirectoryStatus == DirectoryManager.Data.Enums.DirectoryStatus.Admitted
            };

            return (vm, page);
        }

        private async Task SetProcessorLinksAsync(DirectoryEntry entry)
        {
            var processorRaw = entry.Processor?.Trim();
            if (string.IsNullOrWhiteSpace(processorRaw))
            {
                return;
            }

            var parts = processorRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            if (parts.Count == 0)
            {
                return;
            }

            // Cached lookup: processor-part -> DirectoryEntryKey.
            // Built from all active entries, indexed under BOTH the trimmed Name AND
            // the URL slug, so a processor-field value resolves regardless of small
            // formatting differences. The previous version intersected this against
            // the Processor table, which silently dropped any DirectoryEntry whose
            // Name didn't *also* exist in the Processor table — that's why
            // "CoinPayments" never resolved.
            var lookup = await this.cache.GetOrCreateAsync(
                "ProcessorPartToEntryKey_v2",
                async cacheEntry =>
                {
                    cacheEntry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);

                    var entries = await this.directoryEntryRepository.GetAllActiveEntries();

                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var e in entries ?? Enumerable.Empty<DirectoryEntry>())
                    {
                        if (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.DirectoryEntryKey))
                        {
                            continue;
                        }

                        var nameKey = e.Name.Trim();
                        if (!map.ContainsKey(nameKey))
                        {
                            map[nameKey] = e.DirectoryEntryKey;
                        }

                        var slugKey = StringHelpers.UrlKey(e.Name);
                        if (!string.IsNullOrWhiteSpace(slugKey) && !map.ContainsKey(slugKey))
                        {
                            map[slugKey] = e.DirectoryEntryKey;
                        }
                    }

                    return map;
                }) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var resolved = new List<ProcessorPart>(parts.Count);

            foreach (var part in parts)
            {
                string entryKey = string.Empty;

                // Don't link an entry's own processor row back to itself.
                if (!string.Equals(part, entry.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (lookup.TryGetValue(part, out var byName))
                    {
                        entryKey = byName;
                    }
                    else
                    {
                        // Fallback: match by URL slug. Catches "CoinPayments" vs
                        // "Coin Payments", trailing punctuation differences, etc.
                        var partSlug = StringHelpers.UrlKey(part);
                        if (!string.IsNullOrWhiteSpace(partSlug)
                            && lookup.TryGetValue(partSlug, out var bySlug))
                        {
                            entryKey = bySlug;
                        }
                    }
                }

                resolved.Add(new ProcessorPart { Display = part, EntryKey = entryKey });
            }

            this.ViewBag.ProcessorParts = resolved;
        }

        private void ApplyOwnerDisplayNames(DirectoryEntry entry, List<DirectoryEntryReview> reviews)
        {
            if (reviews == null || reviews.Count == 0)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(entry.PgpKey))
            {
                foreach (var r in reviews)
                {
                    r.IsOwner = false;
                    r.DisplayName = string.IsNullOrWhiteSpace(r.DisplayName) ? null : r.DisplayName;
                }

                return;
            }

            var entryFps = PgpFingerprintTools.GetAllFingerprints(entry.PgpKey);

            foreach (var r in reviews)
            {
                var reviewNorm = PgpFingerprintTools.Normalize(r.AuthorFingerprint);
                bool isOwner = entryFps.Any(fp => PgpFingerprintTools.Matches(reviewNorm, fp));
                r.IsOwner = isOwner;
                r.DisplayName = isOwner ? entry.Name : null;
            }
        }

        private void ApplyOwnerDisplayNamesToReplies(DirectoryEntry entry, List<DirectoryEntryReviewComment> replies)
        {
            if (replies == null || replies.Count == 0)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(entry.PgpKey))
            {
                foreach (var c in replies)
                {
                    c.IsOwner = false;
                    c.DisplayName = string.IsNullOrWhiteSpace(c.DisplayName) ? null : c.DisplayName;
                }

                return;
            }

            var entryFps = PgpFingerprintTools.GetAllFingerprints(entry.PgpKey);

            foreach (var c in replies)
            {
                var replyNorm = PgpFingerprintTools.Normalize(c.AuthorFingerprint);
                bool isOwner = entryFps.Any(fp => PgpFingerprintTools.Matches(replyNorm, fp));
                c.IsOwner = isOwner;
                c.DisplayName = isOwner ? entry.Name : null;
            }
        }

        // Flags replies whose AuthorFingerprint matches the directory's own PGP key
        // (SiteConfigSetting.PgpKey) so the UI can label them as official "Moderator" responses.
        private static void ApplyModeratorFlagToReplies(string? sitePgpKey, List<DirectoryEntryReviewComment> replies)
        {
            if (replies == null || replies.Count == 0 || string.IsNullOrWhiteSpace(sitePgpKey))
            {
                return;
            }

            var siteFps = PgpFingerprintTools.GetAllFingerprints(sitePgpKey);
            if (siteFps == null || siteFps.Count == 0)
            {
                return;
            }

            foreach (var c in replies)
            {
                var replyNorm = PgpFingerprintTools.Normalize(c.AuthorFingerprint);
                if (siteFps.Any(fp => PgpFingerprintTools.Matches(replyNorm, fp)))
                {
                    c.IsModerator = true;
                }
            }
        }

        // -------------------------------------------------------------------------
        // Nested Types
        // -------------------------------------------------------------------------
        private sealed class TimelineItem
        {
            public int DirectoryEntryId { get; set; }
            public DateTime Effective { get; set; }
            public DirectoryManager.Data.Enums.DirectoryStatus DirectoryStatus { get; set; }
            public int? SubCategoryId { get; set; }
            public DirectoryManager.Data.Models.Subcategory? SubCategory { get; set; }
        }
    }
}