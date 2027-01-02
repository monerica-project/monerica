using BtcPayServer.API.Interfaces;
using BtcPayServer.API.Models;
using DirectoryManager.Common.Helpers;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Helpers;
using DirectoryManager.DisplayFormatting.Models;
using DirectoryManager.Services.Interfaces;
using DirectoryManager.Utilities;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Utilities.Validation;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Extensions;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Models.Submissions;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Controllers
{
    public partial class SubmissionController : BaseController
    {
        private const string DraftSessionKey = "SubmissionDrafts";
        private const string DraftNotYoursMessage =
            "This draft belongs to a different browser session, or your session has expired. Please start your submission again.";

        private const int MaxLinks = DirectoryManager.Web.Constants.IntegerConstants.MaxAdditionalLinks;
        private const int MaxTagsAddedPerEdit = 5;
        private readonly UserManager<ApplicationUser> userManager;
        private readonly ISubmissionRepository submissionRepository;
        private readonly ISubcategoryRepository subCategoryRepository;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly IDirectoryEntriesAuditRepository auditRepository;
        private readonly IMemoryCache cache;
        private readonly ICacheService cacheHelper;
        private readonly ITagRepository tagRepo;
        private readonly IDirectoryEntryTagRepository entryTagRepo;
        private readonly IAdditionalLinkRepository additionalLinkRepo;
        private readonly IDirectoryEntryGuaranteeRepository guaranteeRepo;
        private readonly IDomainRegistrationDateService domainRegistrationDateService;
        private readonly IProcessorRepository processorRepo;
        private readonly ICaptchaService captcha;
        private readonly IBtcPayServerService btcPay;
        private readonly IDirectoryEntryAdditionalSubcategoryRepository? additionalSubcategoryRepo;
        private readonly ISubmissionBlockedTermRepository blockedTermRepository;
        private readonly ISubmissionBlockedDomainRepository? blockedDomainRepository;

        private readonly ISubmissionLinkChecker? linkChecker;
        private readonly IStaticPublishService? staticPublish;
        private readonly DirectoryManager.Web.Services.Implementations.SubmissionDraftThrottle? draftThrottle;

        // Founded dates come from the listing's links (domain, code host, Wayback), never from the
        // public form; only admins may set or change one.
        private readonly IFoundedDateLookupService? foundedDateLookup;

        // Site-wide cap on outbound "does this link load" checks, so the form can't be used to make
        // the server request arbitrary sites in bulk. Over the cap the check is skipped (in doubt: valid).
        private readonly DirectoryManager.Web.Services.Implementations.SubmissionLinkCheckThrottle? linkCheckThrottle;

        public SubmissionController(
            UserManager<ApplicationUser> userManager,
            ISubmissionRepository submissionRepository,
            ISubcategoryRepository subCategoryRepository,
            IDirectoryEntryRepository directoryEntryRepository,
            IDirectoryEntriesAuditRepository auditRepository,
            IMemoryCache cache,
            ICacheService cacheHelper,
            ITagRepository tagRepo,
            IDirectoryEntryTagRepository entryTagRepo,
            IAdditionalLinkRepository additionalLinkRepo,
            IDirectoryEntryGuaranteeRepository guaranteeRepo,
            IDomainRegistrationDateService domainRegistrationDateService,
            IProcessorRepository processorRepo,
            ICaptchaService captcha,
            ISubmissionBlockedTermRepository blockedTermRepository,
            IBtcPayServerService btcPay,
            IDirectoryEntryAdditionalSubcategoryRepository? additionalSubcategoryRepo = null,
            ISubmissionBlockedDomainRepository? blockedDomainRepository = null,
            ISubmissionLinkChecker? linkChecker = null,
            IStaticPublishService? staticPublish = null,
            DirectoryManager.Web.Services.Implementations.SubmissionDraftThrottle? draftThrottle = null,
            DirectoryManager.Web.Services.Implementations.SubmissionLinkCheckThrottle? linkCheckThrottle = null,
            IFoundedDateLookupService? foundedDateLookup = null)
            : base(cache)
        {
            this.foundedDateLookup = foundedDateLookup;
            this.linkCheckThrottle = linkCheckThrottle;
            this.draftThrottle = draftThrottle;
            this.linkChecker = linkChecker;
            this.staticPublish = staticPublish;
            this.blockedDomainRepository = blockedDomainRepository;
            this.additionalSubcategoryRepo = additionalSubcategoryRepo;
            this.userManager = userManager;
            this.blockedTermRepository = blockedTermRepository;
            this.submissionRepository = submissionRepository;
            this.subCategoryRepository = subCategoryRepository;
            this.directoryEntryRepository = directoryEntryRepository;
            this.auditRepository = auditRepository;
            this.cache = cache;
            this.cacheHelper = cacheHelper;
            this.tagRepo = tagRepo;
            this.entryTagRepo = entryTagRepo;
            this.additionalLinkRepo = additionalLinkRepo;
            this.guaranteeRepo = guaranteeRepo;
            this.domainRegistrationDateService = domainRegistrationDateService;
            this.processorRepo = processorRepo;
            this.captcha = captcha;
            this.btcPay = btcPay;
        }

        [AllowAnonymous]
        [HttpGet("submit")]
        public async Task<IActionResult> CreateAsync(Guid? draft)
        {
            var model = new SubmissionRequest();

            if (draft != null)
            {
                // Drafts are addressed by their unguessable token; the internal number never appears in a URL.
                var submission = await this.FindByTokenAsync(draft.Value);

                if (submission == null || submission.SubmissionStatus != SubmissionStatus.Preview)
                {
                    return this.BadRequest(Constants.StringConstants.SubmissionAlreadySubmitted);
                }

                if (!this.OwnsDraft(submission.SubmissionId))
                {
                    return this.BadRequest(DraftNotYoursMessage);
                }

                model = GetSubmissionCreateModel(submission);

                if (submission.DirectoryEntryId is int draftEntryId)
                {
                    model.CurrentDirectoryStatus =
                        (await this.directoryEntryRepository.GetByIdAsync(draftEntryId))?.DirectoryStatus;
                }

                // ✅ pre-check based on persisted CSV
                model.SelectedTagIdsCsv = submission.SelectedTagIdsCsv;
                model.SelectedTagIds = ParseCsvIds(submission.SelectedTagIdsCsv);
            }

            await this.LoadDropDowns();
            await this.LoadAllTagsForCheckboxesAsync();
            return this.View(model);
        }

        [AllowAnonymous]
        [HttpPost("submit")]
        public async Task<IActionResult> Create(SubmissionRequest model)
        {
            // The public form carries the draft's token, never its internal number: a posted number
            // is ignored, and the draft to update is found by the token alone.
            model.SubmissionId = null;
            this.ModelState.Remove(nameof(model.SubmissionId));

            if (model.DraftToken is Guid draftToken)
            {
                var draft = await this.FindByTokenAsync(draftToken);

                if (draft == null)
                {
                    return this.BadRequest(Constants.StringConstants.SubmissionDoesNotExist);
                }

                model.SubmissionId = draft.SubmissionId;
            }

            // The KYC label is the directory's call, not the submitter's: a visitor's posted label is
            // dropped, and the page they link to is read instead.
            if (!this.User.IsAdmin())
            {
                model.KycPolicy = null;
                this.ModelState.Remove(nameof(model.KycPolicy));
            }

            // Captcha is verified later, at the preview/confirm step (ConfirmAsync), so
            // a wrong answer never discards the changes the user entered on this page.

            // ---- Validate URLs ----
            if (!UrlHelper.IsValidUrl(model.Link ?? string.Empty))
            {
                this.ModelState.AddModelError(nameof(model.Link), "The link is not a valid URL.");
            }
            else if (UrlHelper.IsOnionOrI2p(model.Link))
            {
                // The main Link must be clearnet; Tor/I2P addresses go in Link 2 / Link 3.
                this.ModelState.AddModelError(
                    nameof(model.Link),
                    "The main Link must be a clearnet (http/https) address. Put a Tor (.onion) address in the Tor field and an I2P (.i2p) address in the I2P field.");
            }
            else if (ProbeContentRules.CheckLink(model.Link) is { } linkShapeError)
            {
                // Raw IPs, ports, reserved test domains: refused before anything is fetched.
                this.ModelState.AddModelError(nameof(model.Link), linkShapeError);
            }
            else if (this.linkChecker != null && await this.MainLinkNeedsCheckAsync(model)
                && (this.linkCheckThrottle == null || this.User.IsAdmin() || this.linkCheckThrottle.TryReserve()))
            {
                // Links that can never load (made-up domains etc.) stop here, before the preview,
                // so they never reach the review queue. Uncertain results pass.
                var linkError = await this.linkChecker.CheckAsync(model.Link!, this.HttpContext?.RequestAborted ?? default);
                if (linkError != null)
                {
                    this.ModelState.AddModelError(nameof(model.Link), linkError);
                }
            }

            // Link2/Link3 are Tor/I2P/alt links (still validate as URLs if supplied)
            if (!string.IsNullOrWhiteSpace(model.Link2) && !UrlHelper.IsValidUrl(model.Link2))
            {
                this.ModelState.AddModelError(nameof(model.Link2), "The Tor link is not a valid URL.");
            }
            else if (!string.IsNullOrWhiteSpace(model.Link2) && !UrlHelper.IsOnion(model.Link2))
            {
                // The Tor box takes only the site's own .onion address, never a second clearnet page.
                this.ModelState.AddModelError(
                    nameof(model.Link2),
                    "The Tor field only accepts a Tor address ending in .onion. Leave it empty if the site has none. Other pages of the site do not go here.");
            }

            if (!string.IsNullOrWhiteSpace(model.Link3) && !UrlHelper.IsValidUrl(model.Link3))
            {
                this.ModelState.AddModelError(nameof(model.Link3), "The I2P link is not a valid URL.");
            }
            else if (!string.IsNullOrWhiteSpace(model.Link3) && !UrlHelper.IsI2p(model.Link3))
            {
                this.ModelState.AddModelError(
                    nameof(model.Link3),
                    "The I2P field only accepts an I2P address ending in .i2p. Leave it empty if the site has none. Other pages of the site do not go here.");
            }

            if (!string.IsNullOrWhiteSpace(model.ProofLink) && !UrlHelper.IsValidUrl(model.ProofLink))
            {
                this.ModelState.AddModelError(nameof(model.ProofLink), "The proof link is not a valid URL.");
            }
            else if (!string.IsNullOrWhiteSpace(model.ProofLink))
            {
                // The proof of Monero acceptance must be a page ON the reviewed site itself —
                // its own domain, or its Tor/I2P address. Block-explorer links, screenshots on
                // third-party hosts, etc. are not proof and are rejected. Matched against the
                // main Link and the Tor/I2P Link 2 / Link 3 fields.
                var siteLinks = new[] { model.Link, model.Link2, model.Link3 }
                    .Where(l => !string.IsNullOrWhiteSpace(l));

                if (!siteLinks.Any(l => UrlHelper.HostsRelated(model.ProofLink, l)))
                {
                    this.ModelState.AddModelError(
                        nameof(model.ProofLink),
                        "The proof link must be a page on the site itself (its own domain or .onion) showing it " +
                        "accepts Monero. Blockchain-explorer links and third-party pages are not accepted — " +
                        "remove it, or replace it with a page on " +
                        (UrlHelper.TryGetHost(model.Link) is { } h ? h : "the listed site") + ".");
                }
            }

            if (!string.IsNullOrWhiteSpace(model.KycPolicyUrl))
            {
                if (!UrlHelper.IsValidUrl(model.KycPolicyUrl))
                {
                    this.ModelState.AddModelError(nameof(model.KycPolicyUrl), "The KYC policy page is not a valid URL.");
                }
                else if (!new[] { model.Link, model.Link2, model.Link3 }
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .Any(l => UrlHelper.HostsRelated(model.KycPolicyUrl, l)))
                {
                    this.ModelState.AddModelError(
                        nameof(model.KycPolicyUrl),
                        "The KYC policy page must be on the site itself, such as its terms, FAQ or AML/KYC page.");
                }
            }

            if (!string.IsNullOrWhiteSpace(model.VideoLink) && !UrlHelper.IsValidUrl(model.VideoLink))
            {
                this.ModelState.AddModelError(nameof(model.VideoLink), "The video link is not a valid URL.");
            }

            if (!string.IsNullOrWhiteSpace(model.SourceCodeLink) && !UrlHelper.IsValidUrl(model.SourceCodeLink))
            {
                this.ModelState.AddModelError(nameof(model.SourceCodeLink), "The source code link is not a valid URL.");
            }

            GuaranteeValidation.ValidateGuarantees(model.Guarantees, this.ModelState, model.Link, model.Link2, model.Link3);
            var cleanContacts = ValidateContactRows(model.Contacts, this.ModelState, "Contacts");

            // The form has one contact list and no separate Email / Messenger / Social boxes: when
            // it posted its rows, those three old fields are filled from the list.
            if (model.Contacts is { Count: > 0 })
            {
                (model.Email, model.Messenger, model.Social) = ContactMethodHelper.Mirror(cleanContacts);
            }

            if (this.ModelState.IsValid)
            {
                model.Contacts = cleanContacts;
            }

            // ---- Every link must be different (proof and source code links may equal the main link) ----
            foreach (var (field, message) in DirectoryManager.Utilities.Helpers.LinkUniqueness.FindDuplicates(new (string, string, string?)[]
            {
                (nameof(model.Link), "Link", model.Link),
                (nameof(model.Link2), "Link 2", model.Link2),
                (nameof(model.Link3), "Link 3", model.Link3),
                (nameof(model.ProofLink), "The proof link", model.ProofLink),
                (nameof(model.VideoLink), "The video link", model.VideoLink),
                (nameof(model.SourceCodeLink), "The source code link", model.SourceCodeLink),
                (nameof(model.Social), "Social", model.Social),
                (nameof(model.Messenger), "Messenger", model.Messenger),
                (nameof(model.RelatedLink1), "Related link 1", model.RelatedLink1),
                (nameof(model.RelatedLink2), "Related link 2", model.RelatedLink2),
                (nameof(model.RelatedLink3), "Related link 3", model.RelatedLink3),
            }))
            {
                this.ModelState.AddModelError(field, message);
            }

            // ---- No links straight to programs, installers or archives (new listings and edits) ----
            this.ValidateNoFileDownloadLinks(model);
            await this.ValidateNotProbeContentAsync(model);
            await this.ValidateNoBlockedDomainsAsync(model);

            // Links belong in the dedicated Link fields, not in free-text. Reject URLs
            // pasted into the Description or Note so submitters stop putting them there.
            if (UrlHelper.ContainsUrl(model.Description))
            {
                this.ModelState.AddModelError(
                    nameof(model.Description),
                    "URLs are not allowed in the Description. Please remove the link — put it in the Link fields instead.");
            }

            if (UrlHelper.ContainsUrl(model.Note))
            {
                this.ModelState.AddModelError(
                    nameof(model.Note),
                    "URLs are not allowed in the Note. Please remove the link — put it in the Link fields instead.");
            }

            // ---- Description must not open by repeating the listing name ----
            // "Acme Wallet" / "Acme Wallet is a wallet that..." reads as padding and gets
            // rewritten by hand every time, so reject it at submit instead.
            if (SubmissionTextRules.DescriptionStartsWithName(model.Description, model.Name))
            {
                this.ModelState.AddModelError(
                    nameof(model.Description),
                    $"Do not start the description by repeating the listing name. " +
                    $"The name (\"{model.Name}\") is already shown above the description — " +
                    $"begin with what it does instead, for example \"Accepts Monero for ...\".");
            }

            // ---- Blocked terms (admin-managed blacklist) ----
            await this.ValidateAgainstBlockedTermsAsync(model);

            // Related/Additional links (forum post / docs / proof page, etc.)
            var relatedLinks = NormalizeLinks(
                new[] { model.RelatedLink1, model.RelatedLink2, model.RelatedLink3 },
                MaxLinks);

            for (int i = 0; i < relatedLinks.Count; i++)
            {
                if (!UrlHelper.IsValidUrl(relatedLinks[i]))
                {
                    this.ModelState.AddModelError(string.Empty, $"Related link {i + 1} is not a valid URL.");
                }
            }

            // PGP Key validity is enforced by SubmissionRequest.Validate (IValidatableObject),
            // alongside the [AllowHtml] exemption, so it runs for both submit and edit.

            // ---- Persist checkbox selections into CSV (no JS required) ----
            model.SelectedTagIds = model.SelectedTagIds
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            model.SelectedTagIdsCsv = model.SelectedTagIds.Count == 0
                ? null
                : string.Join(",", model.SelectedTagIds);

            // The founded date is admin-only: a visitor's posted Year/Month/Day is dropped and the
            // date is looked up from the links when the submission is confirmed.
            if (!this.User.IsAdmin())
            {
                model.FoundedYear = model.FoundedMonth = model.FoundedDay = null;
            }

            if (!TryParseFoundedDateParts(model.FoundedYear, model.FoundedMonth, model.FoundedDay, out var foundedDate, out var foundedErr))
            {
                this.ModelState.AddModelError(nameof(model.FoundedYear), foundedErr!);
            }
            else
            {
                // A NEW listing can't claim a founded date earlier than when its domain was
                // registered (people inflating how old a service is). Edits of an existing
                // entry are exempt — a listing's URL can change while keeping its older date.
                await this.ValidateFoundedDateAgainstDomainAsync(model, foundedDate, this.HttpContext.RequestAborted);
            }

            await this.RejectMoneroAcceptedFillerAsync(model.SubCategoryId, model.Description, nameof(model.Description));

            // ---- Note-to-admin length: enforce explicitly. This field uses the custom
            // multi-line model binder, so guarantee an over-length message surfaces as a
            // clear error instead of being silently truncated downstream (the submitter
            // must never think a huge note was sent when it wasn't). Skip if the attribute
            // validation already flagged it, so we don't double up the message. ----
            if (!string.IsNullOrEmpty(model.NoteToAdmin)
                && model.NoteToAdmin.Length > SubmissionRequest.NoteToAdminMaxLength
                && (this.ModelState[nameof(model.NoteToAdmin)]?.Errors.Count ?? 0) == 0)
            {
                this.ModelState.AddModelError(
                    nameof(model.NoteToAdmin),
                    $"Your note to the admin is {model.NoteToAdmin.Length} characters, which is over the {SubmissionRequest.NoteToAdminMaxLength}-character limit. Please shorten it and submit again.");
            }

            // Same for the public Note: no hard maxlength on the field, so surface an explicit
            // over-length error rather than letting a long note get silently truncated.
            if (!string.IsNullOrEmpty(model.Note)
                && model.Note.Length > SubmissionRequest.NoteMaxLength
                && (this.ModelState[nameof(model.Note)]?.Errors.Count ?? 0) == 0)
            {
                this.ModelState.AddModelError(
                    nameof(model.Note),
                    $"Your note is {model.Note.Length} characters, which is over the {SubmissionRequest.NoteMaxLength}-character limit. Please shorten it and submit again.");
            }

            // Same for the Description: no hard maxlength on the field (so a pasted or existing
            // longer description is never silently truncated), so surface an explicit over-length
            // error. The limit matches the DirectoryEntries.Description DB column, so anything the
            // admin side can save also passes here.
            if (!string.IsNullOrEmpty(model.Description)
                && model.Description.Length > SubmissionRequest.DescriptionMaxLength
                && (this.ModelState[nameof(model.Description)]?.Errors.Count ?? 0) == 0)
            {
                this.ModelState.AddModelError(
                    nameof(model.Description),
                    $"Your description is {model.Description.Length} characters, which is over the {SubmissionRequest.DescriptionMaxLength}-character limit. Please shorten it and submit again.");
            }

            // ---- If invalid, reload dropdowns + tag list and return to SubmitEdit ----
            if (!this.ModelState.IsValid)
            {
                await this.LoadDropDowns(model.Processor, CancellationToken.None);
                await this.LoadAllTagsForCheckboxesAsync();
                return this.View("SubmitEdit", model);
            }

            // ---- Emojis aren't allowed in directory submissions — strip them from the free-text
            // fields before the submission is created (nulls/empties are left untouched). ----
            static string? StripE(string? s)
                => string.IsNullOrEmpty(s) ? s : DirectoryManager.Utilities.Validation.UnicodeSanitizer.StripEmoji(s);
            model.Name = StripE(model.Name) ?? string.Empty;
            model.Description = StripE(model.Description) ?? string.Empty;
            model.StreetAddress = StripE(model.StreetAddress);
            model.City = StripE(model.City);
            model.StateRegion = StripE(model.StateRegion);
            model.PostalCode = StripE(model.PostalCode);
            model.Processor = StripE(model.Processor);
            model.Note = StripE(model.Note);
            model.NoteToAdmin = StripE(model.NoteToAdmin);
            model.Messenger = StripE(model.Messenger);
            model.Social = StripE(model.Social);
            model.SuggestedSubCategory = StripE(model.SuggestedSubCategory);
            model.Tags = StripE(model.Tags);

            // ---- Create/update preview submission ----
            return await this.CreateSubmission(model);
        }

        [AllowAnonymous]
        [HttpGet("submission/preview/{token:guid}")]
        public async Task<IActionResult> Preview(Guid token)
        {
            var submission = await this.FindByTokenAsync(token);

            if (submission == null)
            {
                return this.BadRequest(Constants.StringConstants.SubmissionDoesNotExist);
            }

            // A draft (including its private note to the admin) is only shown to the browser
            // session that created it, and only while it is still a draft.
            if (!this.OwnsDraft(submission.SubmissionId))
            {
                return this.BadRequest(DraftNotYoursMessage);
            }

            if (submission.SubmissionStatus != SubmissionStatus.Preview && !this.User.IsAdmin())
            {
                return this.BadRequest(Constants.StringConstants.SubmissionAlreadySubmitted);
            }

            var model = await this.GetSubmissionPreviewAsync(submission);

            return this.View(model);
        }

        [AllowAnonymous]
        [HttpGet("submission/submitedit/{id}")]
        public async Task<IActionResult> SubmitEdit(int id, CancellationToken ct)
        {
            var directoryEntry = await this.directoryEntryRepository.GetByIdAsync(id);

            // A removed listing has no public page; its stored email, contacts and links are not
            // handed to anonymous visitors through the edit form either.
            if (directoryEntry == null ||
                (directoryEntry.DirectoryStatus == DirectoryStatus.Removed && !this.User.IsAdmin()))
            {
                return this.NotFound();
            }

            var entryTags = await this.entryTagRepo.GetTagsForEntryAsync(id);

            var model = GetSubmissionRequestModel(directoryEntry);
            model.CurrentDirectoryStatus = directoryEntry.DirectoryStatus;

            var entryGuarantees = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(id, ct);
            model.Guarantees = entryGuarantees
                .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                .ToList();
            model.Contacts = await this.EntryContactsAsync(id, ct);

            // Existing tags are reflected by the checkbox grid (SelectedTagIds) below — do NOT
            // pre-fill the free-text "Suggested Tags" box, which is only for proposing NEW tags.
            model.Tags = null;

            // ✅ pre-check existing tag ids
            model.SelectedTagIds = entryTags.Select(t => t.TagId).Distinct().ToList();
            model.SelectedTagIdsCsv = string.Join(",", model.SelectedTagIds);

            // ✅ LOAD existing "additional links" for this listing and map to the 3 inputs
            var additional = await this.additionalLinkRepo.GetByDirectoryEntryIdAsync(id, ct);
            var urls = (additional ?? new List<AdditionalLink>())
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.AdditionalLinkId)
                .Select(x => x.Link)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxLinks)
                .ToList();

            model.RelatedLink1 = urls.ElementAtOrDefault(0);
            model.RelatedLink2 = urls.ElementAtOrDefault(1);
            model.RelatedLink3 = urls.ElementAtOrDefault(2);

            await this.SetSelectSubCategoryViewBag();
            await this.LoadDropDowns(model.Processor, ct);
            await this.LoadAllTagsForCheckboxesAsync();

            return this.View("SubmitEdit", model);
        }

        [AllowAnonymous]
        [HttpGet("submission/findexisting")]
        public async Task<IActionResult> FindExisting(int? subCategoryId = null)
        {
            var entries = await this.directoryEntryRepository.GetAllAsync();

            if (!this.User.IsAdmin())
            {
                entries = entries.Where(e => e.DirectoryStatus != DirectoryStatus.Removed).ToList();
            }

            if (subCategoryId.HasValue)
            {
                entries = entries.Where(e => e.SubCategory?.SubCategoryId == subCategoryId.Value).ToList();
            }

            entries = entries.OrderBy(e => e.Name)
                             .ToList();

            this.ViewBag.SubCategories = (await this.subCategoryRepository.GetAllDtoAsync())
                                    .OrderBy(sc => sc.CategoryName)
                                    .ThenBy(sc => sc.Name)
                                    .ToList();

            return this.View(entries);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("submission/audit/{entryId}")]
        public async Task<IActionResult> AuditAync(int entryId)
        {
            var audits = await this.auditRepository.GetAuditsWithSubCategoriesForEntryAsync(entryId);
            var link2Name = await this.cacheHelper.GetSnippetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.cacheHelper.GetSnippetAsync(SiteConfigSetting.Link3Name);
            var canonicalDomain = await this.cacheHelper.GetSnippetAsync(SiteConfigSetting.CanonicalDomain);
            var directoryEntry = await this.directoryEntryRepository.GetByIdAsync(entryId);

            if (directoryEntry == null)
            {
                return this.NotFound();
            }

            var directoryItem = ViewModelConverter.ConvertToViewModels([directoryEntry]).First();
            directoryItem.ItemPath = UrlBuilder.CombineUrl(canonicalDomain, directoryItem.ItemPath);

            this.ViewBag.SelectedDirectoryEntry = directoryItem;

            // Set category and subcategory names for each audit entry
            foreach (var audit in audits)
            {
                if (audit.SubCategory != null)
                {
                    audit.SubCategoryName = CategoryFormatter.Format(audit.SubCategory.Category?.Name, audit.SubCategory.Name);
                }
                else
                {
                    audit.SubCategoryName = "No Subcategory Assigned";
                }
            }

            return this.View("Audit", audits);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("submission/index")]
        public async Task<IActionResult> Index(int? page, int pageSize = Constants.IntegerConstants.DefaultPageSize)
        {
            int pageNumber = page ?? 1;
            if (pageNumber < 1)
            {
                pageNumber = 1;
            }

            var submissions = await this.submissionRepository.GetAllAsync();

            // ✅ Pending first, then newest (UpdateDate ?? CreateDate), then by id
            var ordered = submissions
                .OrderBy(s => s.SubmissionStatus == SubmissionStatus.Pending ? 0 : 1)
                .ThenByDescending(s => s.UpdateDate ?? s.CreateDate)
                .ThenByDescending(s => s.SubmissionId);

            var count = ordered.Count();
            var items = ordered
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var viewModel = new SubmissionPagedList
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = count,
                Items = items
            };

            return this.View(viewModel);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("submission/pending")]
        public async Task<IActionResult> Pending(int? page, int pageSize = Constants.IntegerConstants.DefaultPageSize)
        {
            int pageNumber = page ?? 1;
            if (pageNumber < 1)
            {
                pageNumber = 1;
            }

            var submissions = await this.submissionRepository.GetAllAsync();

            var filtered = submissions
                .Where(s => s.SubmissionStatus == SubmissionStatus.Pending)
                .OrderByDescending(s => s.UpdateDate ?? s.CreateDate)
                .ThenByDescending(s => s.SubmissionId);

            var count = filtered.Count();
            var items = filtered
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var viewModel = new SubmissionPagedList
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = count,
                Items = items
            };

            return this.View("Pending", viewModel);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("submission/{id}")]
        public async Task<IActionResult> Review(int id, CancellationToken ct, bool useProposal = false)
        {
            var submission = await this.submissionRepository.GetByIdAsync(id);
            if (submission == null)
            {
                return this.NotFound();
            }

            await this.RefreshAutomatedSnapshotAsync(submission, ct);

            // An edit that says nothing about contacts is shown with the listing's current ones, so
            // saving this form can't remove any. In memory only.
            if (!submission.HasContactsList && submission.DirectoryEntryId is int contactsEntryId)
            {
                SubmissionContactCarry.Fill(submission, await this.EntryContactsAsync(contactsEntryId, ct));
            }

            // "Edit then approve" from the automated-review page: show the reviewer's suggested
            // version in the form (in memory only; the submitted fields stay as they are until saved,
            // and OriginalSnapshotJson keeps them even after that).
            if (useProposal && submission.ReviewModel != null)
            {
                submission = WithProposal(submission);
                this.ViewBag.UsingProposal = true;
            }

            // A fiat-denominated donation already stores its USD amount in PaidAmount. A
            // pay-what-you-want / top-up donation is recorded directly in XMR (PaidCurrency == "XMR",
            // invoice amount 0), so its USD headline is derived from the captured rate below.
            if (submission.PaidAmount is decimal fiatAmt && fiatAmt > 0 &&
                !string.IsNullOrWhiteSpace(submission.PaidCurrency) &&
                !string.Equals(submission.PaidCurrency, "XMR", StringComparison.OrdinalIgnoreCase))
            {
                this.ViewBag.PaidUsd = fiatAmt;
            }

            // Use the amounts stored on the submission when the payment was recorded; only ask BTCPay
            // (a slow outside call, which made this page take seconds) when they're missing.
            if (submission.PaidXmr is decimal storedXmr && storedXmr > 0)
            {
                this.ViewBag.PaidXmr = storedXmr;
                if (this.ViewBag.PaidUsd is null && submission.PaidUsd is decimal storedUsd && storedUsd > 0)
                {
                    this.ViewBag.PaidUsd = storedUsd;
                }
            }
            else if (submission.PaidUtc is not null && !string.IsNullOrWhiteSpace(submission.BtcPayInvoiceId))
            {
                try
                {
                    using var btcPayTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    btcPayTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                    var xmr = await DirectoryManager.Web.Helpers.BtcPayRetry.RunAsync(() => this.btcPay.GetXmrPaymentMethodOnStoreAsync(
                        this.btcPay.ReviewDonationsStoreId, submission.BtcPayInvoiceId!).WaitAsync(btcPayTimeout.Token), "submission GetXmrPaymentMethodOnStoreAsync");
                    if (xmr is not null && decimal.TryParse(xmr.TotalPaid, out var xmrPaid) && xmrPaid > 0)
                    {
                        this.ViewBag.PaidXmr = xmrPaid;

                        // XMR-recorded donation: derive the USD headline from BTCPay's captured rate
                        // (USD per 1 XMR at payment time).
                        if (this.ViewBag.PaidUsd is null &&
                            decimal.TryParse(xmr.Rate, out var rate) && rate > 0)
                        {
                            this.ViewBag.PaidUsd = Math.Round(xmrPaid * rate, 2, MidpointRounding.AwayFromZero);
                        }
                    }
                }
                catch
                {
                    // best-effort — the amounts just won't show
                }
            }

            // ----------------------------
            // Load all tags for checkbox list (ViewBag.AllTags)
            // ----------------------------
            var allTags = await this.tagRepo.ListAllAsync();
            this.ViewBag.AllTags = allTags
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new TagOptionVm { TagId = t.TagId, Name = t.Name })
                .ToList();

            // ----------------------------
            // Determine selected tag IDs (from submission CSV, with fallback to current listing tags)
            // ----------------------------
            var selectedIds = (submission.SelectedTagIdsCsv ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Select(x => int.TryParse(x, out var id2) ? id2 : 0)
                .Where(x => x > 0)
                .Distinct()
                .ToHashSet();

            if (selectedIds.Count == 0 && submission.DirectoryEntryId.HasValue)
            {
                var current = await this.entryTagRepo.GetTagsForEntryAsync(submission.DirectoryEntryId.Value);
                selectedIds = current.Select(t => t.TagId).ToHashSet();
            }

            this.ViewBag.SelectedTagIds = selectedIds;

            // Selected tag names (for diff output)
            var selectedTagNames = allTags
                .Where(t => selectedIds.Contains(t.TagId))
                .Select(t => t.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // ----------------------------
            // Compare submission vs existing entry (includes tags + related links)
            // ----------------------------
            // A submission sent as NEW whose link is already listed is compared with that listing
            // too, so the reviewer sees what (if anything) differs from what is on file.
            var alreadyListed = submission.DirectoryEntryId.HasValue ? null : await this.FindListingForLinkAsync(submission.Link);
            this.ViewBag.AlreadyListed = alreadyListed;

            if (submission.DirectoryEntryId.HasValue || alreadyListed != null)
            {
                if (submission.SubCategory == null && submission.SubCategoryId.HasValue)
                {
                    submission.SubCategory = await this.subCategoryRepository
                        .GetByIdAsync(submission.SubCategoryId.Value);
                }

                var existing = alreadyListed ?? await this.directoryEntryRepository
                    .GetByIdAsync(submission.DirectoryEntryId!.Value);

                if (existing != null)
                {
                    // existing/current entry tag names
                    var existingTags = await this.entryTagRepo.GetTagsForEntryAsync(existing.DirectoryEntryId);
                    var existingTagNames = existingTags
                        .Select(t => t.Name)
                        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    // optional: keep existing tag string for other UI
                    existing.Tags = string.Join(", ", existingTagNames);

                    // existing/current entry additional links (for related link diff)
                    var existingAdditional = await this.additionalLinkRepo
                        .GetByDirectoryEntryIdAsync(existing.DirectoryEntryId, ct);

                    var entryRelatedLinks = (existingAdditional ?? new List<AdditionalLink>())
                        .OrderBy(x => x.SortOrder)
                        .ThenBy(x => x.AdditionalLinkId)
                        .Select(x => x.Link)
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Take(MaxLinks)
                        .ToList();

                    // existing/current entry deposit guarantees (for the guarantee diff)
                    var existingGuaranteeRows = await this.guaranteeRepo
                        .GetByDirectoryEntryIdAsync(existing.DirectoryEntryId, ct);
                    var entryGuarantees = existingGuaranteeRows
                        .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                        .ToList();

                    this.ViewBag.SensitiveChanges = SubmissionProtectedFields.SensitiveChanges(existing, submission, await this.EntryContactsAsync(existing.DirectoryEntryId, ct));

                    this.ViewBag.Differences = ModelComparisonHelpers.CompareEntries(
                        existing,
                        submission,
                        entryTagNames: existingTagNames,
                        selectedTagNames: selectedTagNames,
                        entryRelatedLinks: entryRelatedLinks,
                        entryGuarantees: entryGuarantees,
                        entryContacts: await this.EntryContactsAsync(existing.DirectoryEntryId, ct));
                }
            }

            // Pre-select the status: the submitted one, else the listing's current one (never
            // silently fall back to the first option, Admitted).
            DirectoryStatus? reviewStatus = submission.DirectoryStatus;
            if ((reviewStatus == null || reviewStatus == DirectoryStatus.Unknown) && submission.DirectoryEntryId is int reviewEntryId)
            {
                reviewStatus = (await this.directoryEntryRepository.GetByIdAsync(reviewEntryId))?.DirectoryStatus;
            }

            this.ViewBag.ReviewDirectoryStatus = reviewStatus;

            // Earlier (or parallel) submissions of the same link, so repeats are easy to spot.
            this.ViewBag.SameLinkSubmissions = await this.submissionRepository
                .ListOthersWithSameLinkAsync(submission.SubmissionId, submission.Link);

            await this.LoadDropDowns(submission.Processor, ct);
            await this.SetSelectSubCategoryViewBag();

            return this.View(submission);
        }

        /// <summary>
        /// A SiteChecker submission holds a copy of the listing from when the check ran. Show (and
        /// therefore approve) the listing as it is NOW, with only the checker's proposal applied, so
        /// approving it can't undo admin edits made since. In memory only: nothing is saved here.
        /// </summary>
        private async Task RefreshAutomatedSnapshotAsync(Submission submission, CancellationToken ct)
        {
            if (!AutomatedSubmissionRefresh.ShouldRefresh(
                    submission.SubmissionStatus == SubmissionStatus.Pending,
                    submission.DirectoryEntryId,
                    submission.NoteToAdmin))
            {
                return;
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(submission.DirectoryEntryId!.Value);
            if (entry == null)
            {
                return;
            }

            var (status, note) = AutomatedSubmissionRefresh.ProposedStatusAndNote(
                submission.DirectoryStatus ?? DirectoryStatus.Unknown,
                submission.Note,
                entry.DirectoryStatus,
                entry.Note);

            SubmissionContentMapper.CopyContentFields(entry, submission);
            submission.DirectoryStatus = status;
            submission.Note = note;

            var tags = await this.entryTagRepo.GetTagsForEntryAsync(entry.DirectoryEntryId);
            var tagNames = string.Join(
                ", ",
                tags.Select(t => t.Name)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            submission.Tags = string.IsNullOrWhiteSpace(tagNames) ? null : tagNames;
            submission.SelectedTagIdsCsv = tags.Count == 0 ? null : string.Join(",", tags.Select(t => t.TagId).Distinct());

            var additional = await this.additionalLinkRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct);
            submission.RelatedLinks = (additional ?? new List<AdditionalLink>())
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.AdditionalLinkId)
                .Select(x => x.Link)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxLinks)
                .ToList();

            var guarantees = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct);
            submission.Guarantees = guarantees
                .OrderBy(g => g.SortOrder)
                .ThenBy(g => g.DirectoryEntryGuaranteeId)
                .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                .ToList();
            submission.Contacts = await this.EntryContactsAsync(entry.DirectoryEntryId, ct);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpPost("submission/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Review(
            int id,
            Submission model,
            int[] selectedTagIds,
            List<string>? relatedLinks,
            List<GuaranteeItem>? guaranteeItems,
            string? foundedYear,
            string? foundedMonth,
            string? foundedDay,
            CancellationToken ct,
            string? decision = null,
            bool confirmSensitive = false,
            string? from = null,
            List<ContactItem>? contactItems = null)
        {
            // The form doesn't post the id, so a validation error re-rendered the page with
            // SubmissionId 0 and the next Save/Delete went to /submission/0. Keep the route id.
            model.SubmissionId = id;

            // The prominent "Approve" button is the same save as choosing "Approved" in the status
            // dropdown: it only sets the status, everything below (checks, audit, log) is shared.
            bool quickApprove = string.Equals(decision, "approve", StringComparison.OrdinalIgnoreCase);
            if (quickApprove)
            {
                // If the approve is stopped by a check, the page re-renders with the dropdown's value.
                this.ViewBag.StatusBeforeQuickApprove = model.SubmissionStatus;
                model.SubmissionStatus = SubmissionStatus.Approved;
                this.ModelState.Remove(nameof(model.SubmissionStatus));
            }

            var returnFrom = SubmissionDecision.NormalizeFrom(from);
            this.ViewBag.ReturnFrom = returnFrom;

            // Guarantees bind to this dedicated parameter, NOT to the Submission's JSON-computed
            // Guarantees property (a computed collection property does not model-bind cleanly and
            // was producing an empty-message ModelState error). Validate the raw rows (catches a
            // link without an amount, etc.), then set them on the model for save + re-render.
            GuaranteeValidation.ValidateGuarantees(guaranteeItems, this.ModelState, model.Link, model.Link2, model.Link3);

            // The listing's own limits (same as the public form), so a submission can never get
            // stuck at approval. Line breaks are already normalized to one character by the model.
            if ((model.Description?.Length ?? 0) > DirectoryManager.Data.Helpers.ListingText.DescriptionMaxLength)
            {
                this.ModelState.AddModelError(
                    nameof(model.Description),
                    $"The description is {model.Description!.Length} characters; listings allow {DirectoryManager.Data.Helpers.ListingText.DescriptionMaxLength}. Please shorten it.");
            }

            if ((model.Note?.Length ?? 0) > DirectoryManager.Data.Helpers.ListingText.NoteMaxLength)
            {
                this.ModelState.AddModelError(
                    nameof(model.Note),
                    $"The note is {model.Note!.Length} characters; listings allow {DirectoryManager.Data.Helpers.ListingText.NoteMaxLength}. Please shorten it.");
            }

            // Note to admin: show a clear error rather than failing at the database.
            if ((model.NoteToAdmin?.Length ?? 0) > Submission.NoteToAdminDbMaxLength)
            {
                this.ModelState.Remove(nameof(model.NoteToAdmin));
                this.ModelState.AddModelError(
                    nameof(model.NoteToAdmin),
                    $"The note to admin is {model.NoteToAdmin!.Length} characters; the limit is {Submission.NoteToAdminDbMaxLength}. Please shorten it.");
            }

            model.Guarantees = guaranteeItems ?? new List<GuaranteeItem>();
            // Contact rows: when the form posted none at all (an older page still open, a scripted
            // call), the submission's own list is kept rather than wiped.
            var storedContactsJson = (await this.submissionRepository.GetByIdAsync(id))?.ContactsJson;
            if (contactItems != null)
            {
                var cleanedContacts = ValidateContactRows(contactItems, this.ModelState, "ContactItems");

                // A submission that said nothing about contacts (older and automated ones) shows
                // empty rows here. Saving those empty rows must not turn into "remove every
                // contact from the listing", so it stays "says nothing" unless a row was filled in.
                if (storedContactsJson == null && cleanedContacts.Count == 0 && !contactItems.Any(c => !string.IsNullOrWhiteSpace(c?.Value)))
                {
                    model.ContactsJson = null;
                }
                else
                {
                    model.Contacts = contactItems;
                    (model.Email, model.Messenger, model.Social) = ContactMethodHelper.Mirror(cleanedContacts);
                }
            }
            else
            {
                model.ContactsJson = storedContactsJson;
            }

            // Restrictions: known countries only (codes or names, saved as sorted codes), a short
            // "other" line, and no Tor "Not Allowed" on a listing with a .onion link.
            RestrictionValidation.AddTo(this.ModelState, model.RestrictedCountries, model.TorPolicy, model.OtherRestrictions, model.Link, model.Link2, model.Link3);
            if (ListingRestrictions.CountriesError(model.RestrictedCountries) == null)
            {
                model.RestrictedCountries = ListingRestrictions.NormalizeCountries(model.RestrictedCountries);
            }

            model.OtherRestrictions = ListingRestrictions.CleanOther(model.OtherRestrictions);

            var normalizedRelated = NormalizeRelatedLinks(relatedLinks, max: 3);

            this.ValidateRelatedLinks(normalizedRelated);

            if (!this.TryApplyFoundedDate(model, foundedYear, foundedMonth, foundedDay, out var foundedDate))
            {
                // ModelState error already set
            }

            if (!this.ModelState.IsValid)
            {
                return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
            }

            // Directory status must be set. Surface as a form error instead of throwing a 500.
            if (model.DirectoryStatus == DirectoryStatus.Unknown)
            {
                this.ModelState.AddModelError(nameof(model.DirectoryStatus), "Select a valid directory status.");
                return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
            }

            var submission = await this.submissionRepository.GetByIdAsync(id);
            if (submission == null)
            {
                return this.NotFound();
            }

            // Approving requires a subcategory. Surface as a form error instead of throwing a 500.
            bool isApproving =
                submission.SubmissionStatus == SubmissionStatus.Pending &&
                model.SubmissionStatus == SubmissionStatus.Approved;

            // Only a Pending submission can be approved (approval is what creates/updates the
            // listing). Marking a Rejected/draft submission "Approved" would publish nothing.
            if (model.SubmissionStatus == SubmissionStatus.Approved
                && submission.SubmissionStatus != SubmissionStatus.Pending
                && submission.SubmissionStatus != SubmissionStatus.Approved)
            {
                this.ModelState.AddModelError(
                    nameof(model.SubmissionStatus),
                    $"This submission is {submission.SubmissionStatus}. Set it back to Pending and save first, then approve it.");
                return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
            }

            // Which listing an edit-submission targets comes from the stored submission, not the form.
            model.DirectoryEntryId = submission.DirectoryEntryId;

            if (isApproving && (model.SubCategoryId == null || model.SubCategoryId == 0))
            {
                this.ModelState.AddModelError(nameof(model.SubCategoryId), "Choose a subcategory before approving.");
                return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
            }

            // The quick Approve button must not slip protected-field changes (main link, contact,
            // PGP key, status ...) through: the admin ticks the confirmation box next to it first.
            if (quickApprove && isApproving && submission.DirectoryEntryId is int quickEntryId)
            {
                var quickEntry = await this.directoryEntryRepository.GetByIdAsync(quickEntryId);
                if (quickEntry != null)
                {
                    var sensitive = SubmissionProtectedFields.SensitiveChanges(quickEntry, model, await this.EntryContactsAsync(quickEntry.DirectoryEntryId));
                    var block = SubmissionDecision.QuickApproveBlockReason(sensitive, confirmSensitive);
                    if (block != null)
                    {
                        this.ViewBag.SensitiveChanges = sensitive;
                        this.ModelState.AddModelError(string.Empty, block);
                        return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
                    }
                }
            }

            var selected = NormalizeSelectedTagIds(selectedTagIds);

            // Keep a copy of what was originally submitted before the admin's edits overwrite it.
            submission.OriginalSnapshotJson ??= submission.CreateSnapshotJson();

            ApplyReviewEditsToSubmission(
                submission,
                model,
                selected,
                normalizedRelated,
                foundedDate);

            try
            {
                await this.ApproveIfNeededAsync(submission, model, selected, normalizedRelated, ct);

                submission.SubmissionStatus = model.SubmissionStatus;
                submission.CountryCode = model.CountryCode;
                submission.KycPolicy = model.KycPolicy;
                submission.Liquidity = model.Liquidity;
                submission.RateType = model.RateType;
                submission.SiteJavaScript = model.SiteJavaScript;
                submission.RestrictedCountries = model.RestrictedCountries;
                submission.VpnPolicy = model.VpnPolicy;
                submission.TorPolicy = model.TorPolicy;
                submission.OtherRestrictions = model.OtherRestrictions;
                submission.Guarantees = model.Guarantees;
                // Copied as stored: the list itself would turn "says nothing" into "no contacts".
                submission.ContactsJson = model.ContactsJson;

                if (model.SubmissionStatus is SubmissionStatus.Approved or SubmissionStatus.Rejected or SubmissionStatus.Spam)
                {
                    var newState = model.SubmissionStatus == SubmissionStatus.Approved
                        ? SubmissionReviewState.Approved
                        : SubmissionReviewState.Rejected;
                    if (submission.ReviewState != newState)
                    {
                        submission.ReviewState = newState;
                        submission.AppendReviewLog($"Admin {this.User?.Identity?.Name}: {model.SubmissionStatus} on the review form.");
                    }
                }

                await this.submissionRepository.UpdateAsync(submission);
            }
            catch (Exception ex)
            {
                // Admin-only screen: surface the real failure so it can be acted on,
                // instead of bubbling to the 500 handler or silently re-rendering.
                var detail = ex.GetBaseException().Message;
                this.ModelState.AddModelError(string.Empty, $"Could not save this submission: {detail}");
                return await this.ReturnInvalidReviewAsync(model, selectedTagIds, normalizedRelated);
            }

            // Back to the queue the admin came from (a quick Approve defaults to the pending list).
            var backTo = quickApprove ? (returnFrom ?? SubmissionDecision.FromPending) : returnFrom;
            if (backTo == null)
            {
                return this.RedirectToAction(nameof(this.Index));
            }

            this.TempData[SubmissionDecision.MessageKey(backTo)] = submission.SubmissionStatus == SubmissionStatus.Approved
                ? $"Approved \"{submission.Name}\" (#{id}) → listing #{submission.DirectoryEntryId}."
                : $"Saved \"{submission.Name}\" (#{id}) as {submission.SubmissionStatus}.";
            return this.LocalRedirect(SubmissionDecision.ReturnPath(backTo));
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpPost("submission/delete/{id}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            await this.submissionRepository.DeleteAsync(id);
            return this.RedirectToAction(nameof(this.Index));
        }

        [AllowAnonymous]
        [HttpGet("submission/success")]
        public IActionResult Success()
        {
            return this.View("Success");
        }

        // The submitter's own status page. Reached only by the submission's unguessable token (the
        // link shown after submitting), so nobody can browse other people's submissions and no
        // internal number appears anywhere. It shows the outcome, never the private note or the
        // review notes.
        [AllowAnonymous]
        [HttpGet("submission/status/{token:guid}")]
        public async Task<IActionResult> Status(Guid token)
        {
            var submission = await this.FindByTokenAsync(token);
            if (submission is null)
            {
                return this.NotFound();
            }

            string? listingPath = null;
            if (submission.SubmissionStatus == SubmissionStatus.Approved && submission.DirectoryEntryId is int entryId)
            {
                var entry = await this.directoryEntryRepository.GetByIdAsync(entryId);
                if (entry != null && entry.DirectoryStatus != DirectoryStatus.Removed)
                {
                    listingPath = "/site/" + entry.DirectoryEntryKey;
                }
            }

            var view = SubmissionPublicStatus.Describe(
                submission.SubmissionStatus,
                askedForRemoval: submission.DirectoryStatus == DirectoryStatus.Removed,
                listingIsPublic: listingPath != null,
                rejectionReasonKey: submission.RejectionReasonKey);

            this.Response.Headers["Cache-Control"] = "no-store";

            return this.View(new SubmissionStatusViewModel
            {
                Token = token,
                Name = string.IsNullOrWhiteSpace(submission.Name) ? "your listing" : submission.Name,
                Link = submission.Link,
                SubmittedUtc = submission.SubmittedUtc,
                Status = view,
                ListingPath = listingPath,
                Paid = submission.PaidUtc is not null,
                CanOpenDraft = submission.SubmissionStatus == SubmissionStatus.Preview && this.OwnsDraft(submission.SubmissionId),
                StatusUrl = this.Url.Action(nameof(this.Status), "Submission", new { token }, this.Request.Scheme) ?? string.Empty,
            });
        }

        private async Task<Submission?> FindByTokenAsync(Guid token) =>
            token == Guid.Empty ? null : await this.submissionRepository.GetByPaymentTokenAsync(token);

        // Optional donation page tied to one submission (unique GUID URL). Shown right after a
        // submission is confirmed — donating is free/optional but helps speed up the review.
        [AllowAnonymous]
        [HttpGet("submission/pay/{token:guid}")]
        public async Task<IActionResult> Pay(Guid token)
        {
            var submission = await this.submissionRepository.GetByPaymentTokenAsync(token);
            if (submission is null)
            {
                return this.NotFound();
            }

            return this.View(new SubmissionPayViewModel
            {
                Token = token,
                Name = string.IsNullOrWhiteSpace(submission.Name) ? "your listing" : submission.Name,
                AlreadyPaid = submission.PaidUtc is not null,
                StatusUrl = this.Url.Action(nameof(this.Status), "Submission", new { token }, this.Request.Scheme) ?? string.Empty,
            });
        }

        // Creates (or reuses) the top-up donation invoice on the review-donations store and
        // sends the submitter to the internal no-JS Monero checkout (a unique address per submission).
        [AllowAnonymous]
        [HttpPost("submission/pay/{token:guid}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PayPost(Guid token, CancellationToken ct)
        {
            var submission = await this.submissionRepository.GetByPaymentTokenAsync(token);
            if (submission is null)
            {
                return this.NotFound();
            }

            var storeId = this.btcPay.ReviewDonationsStoreId;
            if (string.IsNullOrWhiteSpace(storeId))
            {
                // Not configured — send them back to the intro page rather than erroring out.
                return this.RedirectToAction(nameof(this.Pay), new { token });
            }

            // Reuse a still-valid invoice instead of minting duplicates.
            if (!string.IsNullOrWhiteSpace(submission.BtcPayInvoiceId))
            {
                try
                {
                    var existing = await DirectoryManager.Web.Helpers.BtcPayRetry.RunAsync(() => this.btcPay.GetInvoiceOnStoreAsync(storeId, submission.BtcPayInvoiceId!), "submission GetInvoiceOnStoreAsync");
                    if (!existing.IsExpired)
                    {
                        return this.RedirectToAction(nameof(this.PayInvoice), new { token });
                    }
                }
                catch
                {
                    // fall through and create a fresh invoice
                }
            }

            var invoiceRequest = new BtcPayInvoiceRequest
            {
                Amount = null, // top-up: pay-what-you-want
                Currency = "USD",
                Metadata = new Dictionary<string, object>
                {
                    // Tie the BTCPay invoice to this submission's unique GUID. donationType keeps
                    // submission donations distinguishable from verification donations in the
                    // shared review-donations store.
                    ["orderId"] = submission.PaymentToken.ToString(),
                    ["donationType"] = "submission",
                    ["itemDesc"] = $"{await this.cacheHelper.GetSnippetAsync(DirectoryManager.Data.Enums.SiteConfigSetting.SiteName)} submission review donation — {submission.Name}",
                    ["submissionId"] = submission.SubmissionId,
                },
                Checkout = new BtcPayCheckoutOptions
                {
                    RedirectUrl = this.Url.Action(nameof(this.Status), "Submission", new { token }, this.Request.Scheme),
                    DefaultPaymentMethod = "XMR",
                },
            };

            try
            {
                var invoice = await DirectoryManager.Web.Helpers.BtcPayRetry.RunAsync(() => this.btcPay.CreateInvoiceOnStoreAsync(storeId, invoiceRequest), "submission CreateInvoiceOnStoreAsync");
                await this.submissionRepository.SetInvoiceIdAsync(submission.SubmissionId, invoice.Id);
                return this.RedirectToAction(nameof(this.PayInvoice), new { token });
            }
            catch
            {
                // BTCPay refused or is down. Never crash the submitter — their submission is saved.
                this.TempData["PayError"] =
                    "Donations aren't available right now — but your submission is received and in the queue. You can try again later.";
                return this.RedirectToAction(nameof(this.Pay), new { token });
            }
        }

        // No-JS Monero checkout: shows the unique payment address + QR for this submission's
        // donation invoice, server-rendered (BTCPay's own hosted checkout requires JavaScript).
        [AllowAnonymous]
        [HttpGet("submission/pay/{token:guid}/invoice")]
        public async Task<IActionResult> PayInvoice(Guid token, CancellationToken ct)
        {
            var submission = await this.submissionRepository.GetByPaymentTokenAsync(token);
            if (submission is null || string.IsNullOrWhiteSpace(submission.BtcPayInvoiceId))
            {
                return this.RedirectToAction(nameof(this.Pay), new { token });
            }

            var vm = new SubmissionInvoiceViewModel
            {
                Token = token,
                Name = string.IsNullOrWhiteSpace(submission.Name) ? "your listing" : submission.Name,
                Paid = submission.PaidUtc is not null,
            };

            try
            {
                var xmr = await DirectoryManager.Web.Helpers.BtcPayRetry.RunAsync(() => this.btcPay.GetXmrPaymentMethodOnStoreAsync(
                    this.btcPay.ReviewDonationsStoreId, submission.BtcPayInvoiceId!), "submission GetXmrPaymentMethodOnStoreAsync");
                if (xmr is not null && !string.IsNullOrWhiteSpace(xmr.Destination))
                {
                    vm.Address = xmr.Destination;
                    vm.QrDataUri = MoneroQrDataUri(xmr.Destination);
                }
            }
            catch
            {
                // page still renders (with a "refresh" prompt) if BTCPay is momentarily unreachable
            }

            return this.View(vm);
        }

        // Inline base64 PNG QR of a monero: URI — no separate request/JS needed.
        private static string MoneroQrDataUri(string address)
        {
            var uri = $"monero:{address}";
            using var generator = new QRCoder.QRCodeGenerator();
            using var data = generator.CreateQrCode(uri, QRCoder.QRCodeGenerator.ECCLevel.Q);
            using var png = new QRCoder.PngByteQRCode(data);
            var bytes = png.GetGraphic(6);
            return "data:image/png;base64," + Convert.ToBase64String(bytes);
        }

        [AllowAnonymous]
        [HttpGet("submission/findinglisting")]
        public async Task<IActionResult> FindingListing(string? q, int? page, int pageSize = 25)
        {
            var term = (q ?? string.Empty).Trim();

            // Same cap as the public search page: a longer term only costs CPU.
            if (term.Length > 100)
            {
                term = term[..100];
            }

            int p = page.GetValueOrDefault(1);
            if (p < 1)
            {
                p = 1;
            }

            pageSize = Math.Clamp(pageSize, 10, 50);

            var vm = new SubmissionFindingListingVm
            {
                Query = term,
                HasSearched = !string.IsNullOrWhiteSpace(term),
                Page = p,
                PageSize = pageSize
            };

            // Search-first behavior (like Sponsorship): show the search UI only
            if (!vm.HasSearched)
            {
                return this.View("FindingListing", vm);
            }

            // Visitors search the same cached index as the public search page, which leaves out
            // Removed listings (hidden from anonymous visitors everywhere else too). Only a
            // signed-in admin gets the full search, which loads every listing on each request.
            var result = this.User.IsAdmin()
                ? await this.directoryEntryRepository.SearchIncludingRemovedAsync(term, p, pageSize).ConfigureAwait(false)
                : await this.directoryEntryRepository.SearchNonRemovedAsync(term, p, pageSize).ConfigureAwait(false);

            vm.TotalCount = result.TotalCount;

            vm.TotalPages = vm.TotalCount == 0
                ? 1
                : (int)Math.Ceiling(vm.TotalCount / (double)vm.PageSize);

            var now = DateTime.UtcNow;

            vm.Results = (result.Items ?? new List<DirectoryManager.Data.Models.DirectoryEntry>())
                .Select(e => new SubmissionFindingListingRowVm
                {
                    DirectoryEntryId = e.DirectoryEntryId,
                    Name = e.Name ?? string.Empty,
                    Link = e.Link,
                    Status = e.DirectoryStatus.ToString(),
                    Category = e.SubCategory?.Category?.Name ?? string.Empty,
                    Subcategory = e.SubCategory?.Name ?? string.Empty,
                    AgeDays = (int)Math.Max(0, Math.Floor((now - e.CreateDate).TotalDays))
                })
                .ToArray();

            return this.View("FindingListing", vm);
        }

        [AllowAnonymous]
        [HttpPost("confirm")]
        public async Task<IActionResult> ConfirmAsync(Guid token, CancellationToken ct)
        {
            var submission = await this.FindByTokenAsync(token);

            if (submission == null)
            {
                return this.BadRequest(Constants.StringConstants.SubmissionDoesNotExist);
            }

            // Only a draft can be confirmed. Anything else (pending, approved, rejected, spam,
            // removed) has already been through this step and must not be re-queued.
            if (submission.SubmissionStatus != SubmissionStatus.Preview)
            {
                return this.BadRequest(Constants.StringConstants.SubmissionAlreadySubmitted);
            }

            if (!this.OwnsDraft(submission.SubmissionId))
            {
                return this.BadRequest(DraftNotYoursMessage);
            }

            // ---- Captcha (anti-spam) ----
            // Verified at this final confirm step rather than on the edit page, so a
            // wrong captcha never discards the user's changes: the draft submission is
            // kept and the preview is simply re-shown for another attempt.
            if (!this.captcha.IsValid(this.Request))
            {
                this.ModelState.AddModelError(string.Empty, "Captcha was incorrect, please try again.");
                var previewModel = await this.GetSubmissionPreviewAsync(submission);
                return this.View("Preview", previewModel);
            }

            // ---- Same link (or same listing) already waiting for review? Re-checked here because
            // two drafts for one link can be open at once; only the first one sent is accepted. ----
            var confirmDuplicate = await this.PendingDuplicateMessageAsync(
                submission.Link, submission.DirectoryEntryId, submission.SubmissionId);

            if (confirmDuplicate != null)
            {
                this.ModelState.AddModelError(string.Empty, confirmDuplicate);
                var previewModel = await this.GetSubmissionPreviewAsync(submission);
                return this.View("Preview", previewModel);
            }

            // ---- Listed since this draft was made? Then it is an edit of that listing, not a new
            // one. With nothing different from the listing (and no note) there is nothing to review. ----
            if (submission.DirectoryEntryId == null && await this.FindListingForLinkAsync(submission.Link) is DirectoryEntry nowListed)
            {
                await this.AssignExistingProperties(submission, nowListed.DirectoryEntryId);
                submission.DirectoryEntryId = nowListed.DirectoryEntryId;
                await this.KeepCurrentStatusIfUnsetAsync(submission);
                await this.ProtectListingFieldsAsync(submission);
                await this.ReadmitRemovedListingAsync(submission);

                // A removed listing sent in again is a request to list it again, so it always goes to review.
                if (nowListed.DirectoryStatus != DirectoryStatus.Removed
                    && string.IsNullOrWhiteSpace(submission.NoteToAdmin) && await this.MatchesListingAsync(submission, nowListed, ct))
                {
                    this.ModelState.AddModelError(
                        string.Empty,
                        "This site is already listed and your submission is the same as the listing, so nothing was sent. Change something, or add a note to the admin, and submit again.");
                    var previewModel = await this.GetSubmissionPreviewAsync(submission);
                    return this.View("Preview", previewModel);
                }
            }

            // ---- A domain blocked after this draft was made is still refused. ----
            var confirmLinks = new List<string?>
            {
                submission.Link, submission.Link2, submission.Link3, submission.ProofLink, submission.KycPolicyUrl, submission.VideoLink, submission.SourceCodeLink,
                submission.Social, submission.Messenger,
            };
            confirmLinks.AddRange(submission.RelatedLinks);
            var confirmBlocked = await this.BlockedDomainInAsync(confirmLinks.ToArray());

            if (confirmBlocked != null)
            {
                this.ModelState.AddModelError(string.Empty, BlockedDomainMessage("link", confirmBlocked));
                var previewModel = await this.GetSubmissionPreviewAsync(submission);
                return this.View("Preview", previewModel);
            }

            // ✅ If user didn't provide FoundedDate during preview creation,
            // set it now (final submission), using:
            // 1) existing directory entry founded date if present, else
            // 2) domain registration date lookup from the link
            if (submission.FoundedDate is null)
            {
                // 1) Prefer existing listing's founded date if this is tied to an existing entry
                if (submission.DirectoryEntryId.HasValue && submission.DirectoryEntryId.Value > 0)
                {
                    var existing = await this.directoryEntryRepository.GetByIdAsync(submission.DirectoryEntryId.Value);
                    if (existing?.FoundedDate is not null)
                    {
                        submission.FoundedDate = existing.FoundedDate;
                    }
                }

                // 2) Otherwise look it up from the links (domain registration, code host, Wayback)
                if (submission.FoundedDate is null)
                {
                    submission.FoundedDate = await this.LookupFoundedDateAsync(
                        new[] { submission.Link, submission.Link2, submission.Link3, submission.SourceCodeLink }
                            .Concat(submission.RelatedLinks),
                        ct);
                }
            }

            submission.SubmissionStatus = SubmissionStatus.Pending;
            submission.SubmittedUtc ??= DateTime.UtcNow;

            await this.submissionRepository.UpdateAsync(submission);

            // Land on this submission's unique, optional "help cover our review costs" page
            // (one button that mints a pay-what-you-want Monero donation invoice) rather than
            // the generic success/donate page.
            return this.RedirectToAction(nameof(this.Pay), new { token = submission.PaymentToken });
        }

        /// <summary>
        /// Sellers may not pad the description with "XMR accepted": every Monerica listing takes Monero
        /// (owner rule 2026-11-28). Exchanges, payment tools and directories are exempt.
        /// </summary>
        private async Task RejectMoneroAcceptedFillerAsync(int? subCategoryId, string? description, string field)
        {
            if (subCategoryId is not > 0 || !ListingText.SaysMoneroAccepted(description))
            {
                return;
            }

            var sub = await this.subCategoryRepository.GetByIdAsync(subCategoryId.Value);
            if (sub?.Category is { } cat && ListingText.SellerCategoryKeys.Contains(cat.CategoryKey))
            {
                this.ModelState.AddModelError(
                    field,
                    "Please leave out that the business accepts Monero: every listing on this site does. Describe what it sells or offers instead.");
            }
        }

        /// <summary>Best-effort founded date from a listing's links; null when nothing gives one.</summary>
        private async Task<DateOnly?> LookupFoundedDateAsync(IEnumerable<string?> links, CancellationToken ct, int budgetSeconds = 20)
        {
            if (this.foundedDateLookup is null)
            {
                return null;
            }

            // Never hold a request for long: give up after the budget (20 seconds for a submitter,
            // less when an admin is approving, where a slow answer makes the CDN drop the request).
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(budgetSeconds));
            try
            {
                return (await this.foundedDateLookup.LookupAsync(links, budget.Token).ConfigureAwait(false))?.Date;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryParseFoundedDateParts(
            string? yearRaw,
            string? monthRaw,
            string? dayRaw,
            out DateOnly? founded,
            out string? error)
        {
            founded = null;
            error = null;

            var y = (yearRaw ?? "").Trim();
            var m = (monthRaw ?? "").Trim();
            var d = (dayRaw ?? "").Trim();

            // all blank => treat as NULL
            if (string.IsNullOrWhiteSpace(y) &&
                string.IsNullOrWhiteSpace(m) &&
                string.IsNullOrWhiteSpace(d))
            {
                return true;
            }

            // any provided => require all 3
            if (string.IsNullOrWhiteSpace(y) ||
                string.IsNullOrWhiteSpace(m) ||
                string.IsNullOrWhiteSpace(d))
            {
                error = "Founded date requires Year, Month, and Day (YYYY MM DD).";
                return false;
            }

            if (!int.TryParse(y, out var yy) ||
                !int.TryParse(m, out var mm) ||
                !int.TryParse(d, out var dd))
            {
                error = "Founded date must be numeric (YYYY MM DD).";
                return false;
            }

            // sanity (optional)
            if (yy < 1000 || yy > DateTime.UtcNow.Year + 1)
            {
                error = "Founded year looks invalid.";
                return false;
            }

            try
            {
                founded = new DateOnly(yy, mm, dd);
                return true;
            }
            catch
            {
                error = "Founded date is not a real calendar date.";
                return false;
            }
        }

        /// <summary>
        /// For NEW listings only, rejects a supplied founded date that predates the domain's
        /// registration (creation) date — this stops a submitter claiming a service is older
        /// than its domain has existed. Skipped when:
        /// <list type="bullet">
        /// <item>no founded date was supplied (nothing to check),</item>
        /// <item>the submission edits an existing entry (<see cref="SubmissionRequest.DirectoryEntryId"/>
        /// is set) — a listing's URL can legitimately change while keeping its original, earlier date,</item>
        /// <item>the registration date can't be determined (onion/i2p/IP/invalid link, or lookup
        /// failure) — a lookup problem must never block a legitimate submission.</item>
        /// </list>
        /// </summary>
        private async Task ValidateFoundedDateAgainstDomainAsync(
            SubmissionRequest model,
            DateOnly? foundedDate,
            CancellationToken ct)
        {
            if (foundedDate is null)
            {
                return;
            }

            // Existing listing (edit) — exempt so a changed URL can keep the older date.
            if (model.DirectoryEntryId is not null && model.DirectoryEntryId.Value > 0)
            {
                return;
            }

            // Only clearnet links have a lookupable registration date.
            if (string.IsNullOrWhiteSpace(model.Link) ||
                !UrlHelper.IsValidUrl(model.Link) ||
                UrlHelper.IsOnionOrI2p(model.Link))
            {
                return;
            }

            DateOnly? registrationDate;
            try
            {
                registrationDate = await this.domainRegistrationDateService
                    .GetDomainRegistrationDateAsync(model.Link, ct)
                    .ConfigureAwait(false);
            }
            catch
            {
                // Registration lookups are best-effort; never block a submission on failure.
                return;
            }

            if (registrationDate is not null && foundedDate.Value < registrationDate.Value)
            {
                this.ModelState.AddModelError(
                    nameof(model.FoundedYear),
                    $"The founded date ({foundedDate.Value.ToString(DirectoryManager.Common.Constants.StringConstants.DateFormat)}) is before the domain was registered " +
                    $"({registrationDate.Value.ToString(DirectoryManager.Common.Constants.StringConstants.DateFormat)}). A listing can't be older than its domain — " +
                    $"please correct the founded date, or leave the Year/Month/Day blank to omit it.");
            }
        }

        private static List<int> ParseCsvIds(string? csv)
        {
            if (string.IsNullOrWhiteSpace(csv))
            {
                return new List<int>();
            }

            return csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Select(x => int.TryParse(x, out var id) ? id : (int?)null)
                .Where(x => x.HasValue && x.Value > 0)
                .Select(x => x!.Value)
                .Distinct()
                .ToList();
        }

        // Message for the submitter when the same link, or an edit of the same listing, is already
        // waiting for review; null when this submission may go ahead.
        /// <summary>The live listing with this main link (with or without a trailing slash), if any.</summary>
        private async Task<DirectoryEntry?> FindListingForLinkAsync(string? link)
        {
            var l = (link ?? string.Empty).Trim();
            if (l.Length == 0)
            {
                return null;
            }

            return await this.directoryEntryRepository.GetByLinkAsync(l)
                ?? await this.directoryEntryRepository.GetByLinkAsync(l.EndsWith('/') ? l[..^1] : l + "/");
        }

        /// <summary>True when the submission would change nothing on the listing (same check the review page shows as "Differences").</summary>
        private async Task<bool> MatchesListingAsync(Submission submission, DirectoryEntry entry, CancellationToken ct)
        {
            var entryTags = (await this.entryTagRepo.GetTagsForEntryAsync(entry.DirectoryEntryId))
                .Select(t => t.Name)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // No tags picked on the submission means "keep the listing's tags", as on the review page.
            var pickedIds = ParseCsvIds(submission.SelectedTagIdsCsv).ToHashSet();
            var pickedTags = pickedIds.Count == 0
                ? entryTags
                : (await this.tagRepo.ListAllAsync())
                    .Where(t => pickedIds.Contains(t.TagId))
                    .Select(t => t.Name)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToList();

            var entryRelated = ((await this.additionalLinkRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct)) ?? new List<AdditionalLink>())
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.AdditionalLinkId)
                .Select(x => x.Link)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxLinks)
                .ToList();

            var entryGuarantees = (await this.guaranteeRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId, ct))
                .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                .ToList();

            var differences = ModelComparisonHelpers.CompareEntries(
                entry,
                submission,
                entryTagNames: entryTags,
                selectedTagNames: pickedTags,
                entryRelatedLinks: entryRelated,
                entryGuarantees: entryGuarantees,
                entryContacts: await this.EntryContactsAsync(entry.DirectoryEntryId, ct));

            return differences.Contains(ModelComparisonHelpers.NoDifferencesText, StringComparison.Ordinal);
        }

        private async Task<string?> PendingDuplicateMessageAsync(string? link, int? directoryEntryId, int? excludeSubmissionId)
        {
            var existing = await this.submissionRepository.FindPendingDuplicateAsync(link, directoryEntryId, excludeSubmissionId);

            if (existing == null)
            {
                return null;
            }

            return directoryEntryId != null && existing.DirectoryEntryId == directoryEntryId
                ? "Changes to this listing were already submitted and are waiting for review. " +
                  "Please wait until they have been reviewed before submitting more."
                : "This link was already submitted and is waiting for review. " +
                  "There is no need to submit it again.";
        }

        // Rejects any link that points straight at a program, script, installer, disk image or
        // archive. Runs on the form step, so the submitter sees it before the captcha.
        private void ValidateNoFileDownloadLinks(SubmissionRequest model)
        {
            foreach (var (key, label, value) in LinkFields(model))
            {
                var ext = UrlHelper.BlockedFileExtension(value);

                if (ext != null)
                {
                    this.ModelState.AddModelError(key, FileDownloadLinkMessage(label, ext));
                }
            }
        }

        // Every link field a submitter can fill in, with its form key and a readable label.
        private static List<(string Key, string Label, string? Value)> LinkFields(SubmissionRequest model)
        {
            var fields = new List<(string Key, string Label, string? Value)>
            {
                (nameof(model.Link), "Link", model.Link),
                (nameof(model.Link2), "Link 2", model.Link2),
                (nameof(model.Link3), "Link 3", model.Link3),
                (nameof(model.ProofLink), "Proof link", model.ProofLink),
                (nameof(model.KycPolicyUrl), "KYC policy page", model.KycPolicyUrl),
                (nameof(model.VideoLink), "Video link", model.VideoLink),
                (nameof(model.SourceCodeLink), "Source code link", model.SourceCodeLink),
                (nameof(model.RelatedLink1), "Related link 1", model.RelatedLink1),
                (nameof(model.RelatedLink2), "Related link 2", model.RelatedLink2),
                (nameof(model.RelatedLink3), "Related link 3", model.RelatedLink3),
            };

            for (int i = 0; i < (model.Guarantees?.Count ?? 0); i++)
            {
                fields.Add(($"Guarantees[{i}].Link", $"Guarantee {i + 1} proof link", model.Guarantees![i].Link));
            }

            // Social and Messenger become live links on the listing page, so when they hold a web
            // address it gets the same checks as every other link (blocked domains, raw IPs and
            // ports, test hosts, file downloads). Handles and e-mail addresses are left alone.
            foreach (var (key, label, value) in new[]
                     {
                         (nameof(model.Social), "Social", model.Social),
                         (nameof(model.Messenger), "Messenger", model.Messenger),
                     })
            {
                var v = (value ?? string.Empty).Trim();
                if (v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || v.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    fields.Add((key, label, v));
                }
            }

            return fields;
        }

        // Test/probe content (see ProbeContentRules), an unknown subcategory id, and edits that
        // only pile tags onto a listing are refused on the form, before a draft is saved.
        private async Task ValidateNotProbeContentAsync(SubmissionRequest model)
        {
            foreach (var (key, _, value) in LinkFields(model))
            {
                if (key == nameof(model.Link) || (this.ModelState[key]?.Errors.Count ?? 0) > 0)
                {
                    continue; // the main link is checked where the link checker runs
                }

                if (ProbeContentRules.CheckLink(value) is { } reason)
                {
                    this.ModelState.AddModelError(key, reason);
                }
            }

            if (ProbeContentRules.LooksLikeTestName(model.Name))
            {
                this.ModelState.AddModelError(nameof(model.Name), ProbeContentRules.TestNameMessage);
            }

            // A listing is another business's website, never this directory itself.
            if (Uri.TryCreate((model.Link ?? string.Empty).Trim(), UriKind.Absolute, out var mainLink)
                && (mainLink.Host.Equals("monerica.com", StringComparison.OrdinalIgnoreCase)
                    || mainLink.Host.EndsWith(".monerica.com", StringComparison.OrdinalIgnoreCase))
                && (this.ModelState[nameof(model.Link)]?.Errors.Count ?? 0) == 0)
            {
                this.ModelState.AddModelError(nameof(model.Link), "Enter the website of the business you are submitting.");
            }

            // One letter or a single word is not a description.
            var descriptionLength = (model.Description ?? string.Empty).Trim().Length;
            if (descriptionLength > 0 && descriptionLength < 20
                && (this.ModelState[nameof(model.Description)]?.Errors.Count ?? 0) == 0)
            {
                this.ModelState.AddModelError(nameof(model.Description), "Please describe the business in at least a short sentence (20 characters or more).");
            }

            if (ProbeContentRules.LooksLikeTestText(model.Description))
            {
                this.ModelState.AddModelError(nameof(model.Description), ProbeContentRules.TestTextMessage);
            }

            if (ProbeContentRules.LooksLikeTestText(model.Note))
            {
                this.ModelState.AddModelError(nameof(model.Note), ProbeContentRules.TestTextMessage);
            }

            if (ProbeContentRules.LooksLikeTestText(model.NoteToAdmin))
            {
                this.ModelState.AddModelError(nameof(model.NoteToAdmin), ProbeContentRules.TestTextMessage);
            }

            if (ProbeContentRules.IsReservedEmail(model.Email))
            {
                this.ModelState.AddModelError(nameof(model.Email), ProbeContentRules.ReservedEmailMessage);
            }

            // A made-up subcategory id used to crash the save (foreign key) instead of showing an error.
            if (model.SubCategoryId is int subId && subId > 0
                && await this.subCategoryRepository.GetByIdAsync(subId) == null)
            {
                this.ModelState.AddModelError(nameof(model.SubCategoryId), "Please choose a subcategory from the list.");
            }

            // Tag stuffing: an edit of an existing listing may add a few tags, not tick the whole list.
            if (model.DirectoryEntryId is int entryId && entryId > 0 && !this.User.IsAdmin())
            {
                var current = (await this.entryTagRepo.GetTagsForEntryAsync(entryId)).Select(t => t.TagId).ToHashSet();
                var added = (model.SelectedTagIds ?? new List<int>()).Where(id => id > 0).Distinct().Count(id => !current.Contains(id));
                if (added > MaxTagsAddedPerEdit)
                {
                    this.ModelState.AddModelError(
                        string.Empty,
                        $"You can add up to {MaxTagsAddedPerEdit} tags in one edit. Tick only the tags that clearly apply to this listing.");
                }
            }
        }

        // Links to websites on the admin-managed blocked-domains list are refused on the form.
        private async Task ValidateNoBlockedDomainsAsync(SubmissionRequest model)
        {
            if (this.blockedDomainRepository == null)
            {
                return;
            }

            IReadOnlyList<DirectoryManager.Data.Models.SubmissionBlockedDomain> blocked;
            try
            {
                blocked = await this.blockedDomainRepository.GetEnabledAsync();
            }
            catch
            {
                return;
            }

            if (blocked.Count == 0)
            {
                return;
            }

            foreach (var (key, label, value) in LinkFields(model))
            {
                var hit = UrlHelper.MatchBlockedDomain(value, blocked.Select(b => b.Domain));
                if (hit == null)
                {
                    continue;
                }

                var custom = blocked.FirstOrDefault(b => b.Domain == hit)?.Message;
                this.ModelState.AddModelError(
                    key,
                    string.IsNullOrWhiteSpace(custom) ? BlockedDomainMessage(label, hit) : custom!);
            }
        }

        // The first blocked domain any of these links is on, or null (also null if the list can't be read).
        private async Task<string?> BlockedDomainInAsync(params string?[] links)
        {
            if (this.blockedDomainRepository == null)
            {
                return null;
            }

            try
            {
                var blocked = (await this.blockedDomainRepository.GetEnabledAsync()).Select(b => b.Domain).ToList();
                return links.Select(l => UrlHelper.MatchBlockedDomain(l, blocked)).FirstOrDefault(h => h != null);
            }
            catch
            {
                return null;
            }
        }

        internal static string BlockedDomainMessage(string label, string domain) =>
            $"The {label} goes to {domain}, which is not accepted on this directory. " +
            "Please link to the business's own website instead.";

        internal static string FileDownloadLinkMessage(string label, string ext) =>
            $"The {label} points to a .{ext} file. Links must go to a web page, not to a file to download " +
            "(programs, installers and archives are not allowed). Please link to the site's page instead.";

        /// <summary>
        /// Checks the submitter's free-text fields against the admin-managed blocked-term
        /// list and adds a model error per offending field. Fail-open: if the list can't be
        /// read, a submission is never blocked by an infrastructure problem.
        /// </summary>
        private async Task ValidateAgainstBlockedTermsAsync(SubmissionRequest model)
        {
            IReadOnlyList<DirectoryManager.Data.Models.SubmissionBlockedTerm> terms;

            try
            {
                terms = await this.blockedTermRepository.GetEnabledAsync();
            }
            catch
            {
                return;
            }

            if (terms.Count == 0)
            {
                return;
            }

            var fields = new (string Key, string Label, string? Value)[]
            {
                (nameof(model.Name), "Name", model.Name),
                (nameof(model.Description), "Description", model.Description),
                (nameof(model.Note), "Note", model.Note),
                (nameof(model.NoteToAdmin), "Note to admin", model.NoteToAdmin),
            };

            foreach (var (key, label, value) in fields)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var hit = terms.FirstOrDefault(t => SubmissionTextRules.ContainsTerm(value, t.Term));

                if (hit == null)
                {
                    continue;
                }

                var message = string.IsNullOrWhiteSpace(hit.Message)
                    ? $"The {label} contains wording that is not allowed in this directory " +
                      $"(\"{hit.Term.Replace("*", " … ", StringComparison.Ordinal).Trim()}\"). " +
                      "Please remove it and submit again."
                    : hit.Message!;

                this.ModelState.AddModelError(key, message);
            }
        }

        private static List<string> NormalizeLinks(IEnumerable<string?>? links, int max)
        {
            return (links ?? Array.Empty<string?>())
                .Select(x => (x ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .ToList();
        }

        private static HashSet<int> ParseIdsCsv(string? csv)
        {
            if (string.IsNullOrWhiteSpace(csv))
            {
                return new HashSet<int>();
            }

            return csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Select(s => int.TryParse(s, out var id) ? id : 0)
                .Where(id => id > 0)
                .Distinct()
                .ToHashSet();
        }

        private static SubmissionRequest GetSubmissionRequestModel(Data.Models.DirectoryEntry directoryEntry)
        {
            return new SubmissionRequest()
            {
                Email = directoryEntry.Email,
                Messenger = directoryEntry.Messenger,
                Social = directoryEntry.Social,
                Description = directoryEntry.Description ?? string.Empty,
                Link = directoryEntry.Link,
                Link2 = directoryEntry.Link2 ?? string.Empty,
                Link3 = directoryEntry.Link3 ?? string.Empty,
                StreetAddress = directoryEntry.StreetAddress,
                City = directoryEntry.City,
                StateRegion = directoryEntry.StateRegion,
                PostalCode = directoryEntry.PostalCode,
                ProofLink = directoryEntry.ProofLink,
                VideoLink = directoryEntry.VideoLink,
                SourceCodeLink = directoryEntry.SourceCodeLink,
                Name = directoryEntry.Name,
                Note = directoryEntry.Note,
                Processor = directoryEntry.Processor,
                SubCategoryId = directoryEntry.SubCategoryId,
                DirectoryEntryId = directoryEntry.DirectoryEntryId,
                DirectoryStatus = directoryEntry.DirectoryStatus,
                KycPolicy = directoryEntry.KycPolicy,
                Liquidity = directoryEntry.Liquidity,
                RateType = directoryEntry.RateType,
                SiteJavaScript = directoryEntry.SiteJavaScript,
                RestrictedCountries = ListingRestrictions.ToInputText(directoryEntry.RestrictedCountries),
                VpnPolicy = directoryEntry.VpnPolicy,
                TorPolicy = directoryEntry.TorPolicy,
                OtherRestrictions = directoryEntry.OtherRestrictions,
                CountryCode = directoryEntry.CountryCode,
                PgpKey = directoryEntry.PgpKey,
                RelatedLink1 = null,
                RelatedLink2 = null,
                RelatedLink3 = null,
                FoundedYear = directoryEntry.FoundedDate?.Year.ToString("0000"),
                FoundedMonth = directoryEntry.FoundedDate?.Month.ToString("00"),
                FoundedDay = directoryEntry.FoundedDate?.Day.ToString("00"),
            };
        }

        private static SubmissionRequest GetSubmissionCreateModel(Submission submission)
        {
            var related = submission.RelatedLinks ?? new List<string>();

            return new SubmissionRequest()
            {
                DraftToken = submission.PaymentToken,
                SubCategoryId = submission.SubCategoryId == null ? null : submission.SubCategoryId,
                NoteToAdmin = submission.NoteToAdmin,
                Email = submission.Email,
                Messenger = submission.Messenger,
                Social = submission.Social,
                Description = submission.Description,
                DirectoryEntryId = submission.DirectoryEntryId,
                DirectoryStatus = submission.DirectoryStatus,
                Link = submission.Link,
                Link2 = submission.Link2,
                Link3 = submission.Link3,
                ProofLink = submission.ProofLink,
                VideoLink = submission.VideoLink,
                SourceCodeLink = submission.SourceCodeLink,
                StreetAddress = submission.StreetAddress,
                City = submission.City,
                StateRegion = submission.StateRegion,
                PostalCode = submission.PostalCode,
                Name = submission.Name,
                Note = submission.Note,
                Processor = submission.Processor,
                SuggestedSubCategory = submission.SuggestedSubCategory,
                Tags = submission.Tags,
                CountryCode = submission.CountryCode,
                KycPolicy = submission.KycPolicy,
                KycPolicyUrl = submission.KycPolicyUrl,
                Liquidity = submission.Liquidity,
                RateType = submission.RateType,
                SiteJavaScript = submission.SiteJavaScript,
                RestrictedCountries = ListingRestrictions.ToInputText(submission.RestrictedCountries),
                VpnPolicy = submission.VpnPolicy,
                TorPolicy = submission.TorPolicy,
                OtherRestrictions = submission.OtherRestrictions,
                Guarantees = submission.Guarantees,
                Contacts = submission.Contacts,
                PgpKey = submission.PgpKey,
                RelatedLink1 = related.ElementAtOrDefault(0),
                RelatedLink2 = related.ElementAtOrDefault(1),
                RelatedLink3 = related.ElementAtOrDefault(2),
                FoundedYear = submission.FoundedDate?.Year.ToString("0000"),
                FoundedMonth = submission.FoundedDate?.Month.ToString("00"),
                FoundedDay = submission.FoundedDate?.Day.ToString("00"),
            };
        }

        private async Task<int?> GetExistingEntryAsync(SubmissionRequest request)
        {
            var link = request.Link ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(link))
            {
                var existingLink = await this.directoryEntryRepository.GetByLinkAsync(link);
                if (existingLink != null)
                {
                    return existingLink.DirectoryEntryId;
                }

                var linkVariation = link.EndsWith("/") ? link[..^1] : $"{link}/";
                var existingLinkVariation1 = await this.directoryEntryRepository.GetByLinkAsync(linkVariation);
                if (existingLinkVariation1 != null)
                {
                    return existingLinkVariation1.DirectoryEntryId;
                }
            }

            var name = request.Name ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(name))
            {
                var existingName = await this.directoryEntryRepository.GetByNameAsync(name);
                if (existingName != null)
                {
                    return existingName.DirectoryEntryId;
                }
            }

            return null;
        }

        private async Task SetSelectSubCategoryViewBag()
        {
            var subCategories = (await this.subCategoryRepository.GetAllDtoAsync())
                .Where(sc => sc.IsEnabled)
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

        // New listings always; edits only when the main link was changed (an untouched link on
        // an existing listing is the site checker's job, not the submitter's).
        private async Task<bool> MainLinkNeedsCheckAsync(SubmissionRequest model)
        {
            if (model.DirectoryEntryId is not int entryId || entryId <= 0)
            {
                return true;
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(entryId);
            return entry == null
                || !string.Equals((entry.Link ?? string.Empty).Trim().TrimEnd('/'), (model.Link ?? string.Empty).Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        }

        private async Task<SubmissionPreviewModel> GetSubmissionPreviewAsync(Submission submission)
        {
            var link2Name = await this.cacheHelper.GetSnippetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.cacheHelper.GetSnippetAsync(SiteConfigSetting.Link3Name);

            if (submission.SubCategoryId != null)
            {
                submission.SubCategory = await this.subCategoryRepository.GetByIdAsync(submission.SubCategoryId.Value);
            }

            var tagsList = (submission.Tags?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>())
                           .Select(t => t.Trim())
                           .Where(t => t.Length > 0)
                           .ToList();

            var subcatName = submission.SubCategory != null
                ? CategoryFormatter.Format(submission.SubCategory.Category?.Name, submission.SubCategory.Name)
                : "No Subcategory Assigned";

            string? currentListingPath = null;
            if (submission.DirectoryEntryId is int existingId && existingId > 0)
            {
                var existing = await this.directoryEntryRepository.GetByIdAsync(existingId);
                if (existing != null && !string.IsNullOrWhiteSpace(existing.DirectoryEntryKey))
                {
                    currentListingPath = "/site/" + existing.DirectoryEntryKey;
                }
            }

            return new SubmissionPreviewModel
            {
                KycPolicyUrl = submission.KycPolicyUrl,
                ListingPath = "/site/" + StringHelpers.UrlKey(submission.Name ?? string.Empty),
                CurrentListingPath = currentListingPath,
                DirectoryEntryViewModel = new DirectoryEntryViewModel
                {
                    DateOption = DisplayFormatting.Enums.DateDisplayOption.NotDisplayed,
                    IsSponsored = false,
                    Link2Name = link2Name,
                    Link3Name = link3Name,
                    Link = submission.Link,
                    Name = submission.Name,
                    Email = submission.Email,
                    Messenger = submission.Messenger,
                    Social = submission.Social,
                    Description = submission.Description,
                    DirectoryEntryId = submission.DirectoryEntryId ?? 0,
                    DirectoryStatus = (submission.DirectoryStatus == null || submission.DirectoryStatus == DirectoryStatus.Unknown)
                            ? DirectoryStatus.Admitted
                            : submission.DirectoryStatus.Value,
                    Link2 = submission.Link2,
                    Link3 = submission.Link3,
                    StreetAddress = submission.StreetAddress,
                    City = submission.City,
                    StateRegion = submission.StateRegion,
                    PostalCode = submission.PostalCode,
                    Note = submission.Note,
                    Processor = submission.Processor,
                    SubCategoryId = submission.SubCategoryId,
                    Tags = tagsList,
                    CountryCode = submission.CountryCode,
                    KycPolicy = submission.KycPolicy,
                    Liquidity = submission.Liquidity,
                    RateType = submission.RateType,
                    SiteJavaScript = submission.SiteJavaScript,
                    RestrictedCountries = submission.RestrictedCountries,
                    VpnPolicy = submission.VpnPolicy,
                    TorPolicy = submission.TorPolicy,
                    OtherRestrictions = submission.OtherRestrictions,
                    Guarantees = submission.Guarantees,
                    Contacts = submission.Contacts,
                    FoundedDate = submission.FoundedDate,
                },
                SubmissionId = submission.SubmissionId,
                Token = submission.PaymentToken,
                NoteToAdmin = submission.NoteToAdmin,
                SubcategoryName = subcatName,
                RelatedLinks = submission.RelatedLinks.Take(MaxLinks).ToList(),
            };
        }

        // Re-renders the submit form with an error, reloading EVERY dropdown and the tag grid
        // (not just subcategories), so the submitter's country, processor and tag picks survive.
        private async Task<IActionResult> SubmitEditWithErrorAsync(SubmissionRequest model, string message)
        {
            this.ModelState.AddModelError(string.Empty, message);
            await this.LoadDropDowns(model.Processor, CancellationToken.None);
            await this.LoadAllTagsForCheckboxesAsync();
            return this.View("SubmitEdit", model);
        }

        private async Task<IActionResult> CreateSubmission(SubmissionRequest model)
        {
            if (!await this.HasChangesAsync(model) &&
                string.IsNullOrWhiteSpace(model.NoteToAdmin))
            {
                // Never show the success page when nothing was queued: say so, and keep the form.
                return await this.SubmitEditWithErrorAsync(
                    model,
                    "No changes were detected compared with the current listing, so nothing was submitted. Change something, or add a note to the admin, and submit again.");
            }

            if ((model.SubCategoryId == null || model.SubCategoryId == 0) &&
                string.IsNullOrWhiteSpace(model.SuggestedSubCategory))
            {
                return await this.SubmitEditWithErrorAsync(model, "You must select a subcategory or supply a suggested one.");
            }

            var duplicateMessage = await this.PendingDuplicateMessageAsync(model.Link, model.DirectoryEntryId, model.SubmissionId);

            if (duplicateMessage != null)
            {
                return await this.SubmitEditWithErrorAsync(model, duplicateMessage);
            }

            var submissionModel = this.FormatSubmissionRequest(model);
            var submissionId = model.SubmissionId;
            Guid draftToken;

            if (submissionId == null)
            {
                // Submit-edit posts the entry id explicitly (hidden field); a public submit
                // that happens to match an existing listing discovers it by link/name below.
                var submitterEditedEntry = submissionModel.DirectoryEntryId != null;
                var existingDirectoryEntryId = submissionModel.DirectoryEntryId ?? await this.GetExistingEntryAsync(model);

                // Only for a pure override (the submitter did NOT explicitly edit an entry) do we
                // copy the existing listing's status/KYC onto the submission — otherwise the
                // submitter's own edits to those fields would be clobbered by the stored values.
                if (existingDirectoryEntryId != null && !submitterEditedEntry)
                {
                    await this.AssignExistingProperties(submissionModel, existingDirectoryEntryId.Value);
                }

                submissionModel.DirectoryEntryId = existingDirectoryEntryId;
                await this.KeepCurrentStatusIfUnsetAsync(submissionModel);
                await this.ProtectListingFieldsAsync(submissionModel);
                await this.ReadmitRemovedListingAsync(submissionModel);

                if (this.draftThrottle != null && !this.User.IsAdmin() && !this.draftThrottle.TryReserve())
                {
                    // The free hourly allowance is used up (normally by a script). A real visitor is
                    // not turned away: solving a captcha lets the draft through, up to a second,
                    // larger ceiling. Without a correct captcha the form comes back with one on it.
                    var solved = this.Request.HasFormContentType
                        && string.Equals(this.Request.Form["CaptchaContext"].ToString(), "draft", StringComparison.Ordinal)
                        && this.captcha.IsValid(this.Request);

                    if (!solved || !this.draftThrottle.TryReserveWithCaptcha())
                    {
                        this.ViewBag.RequireDraftCaptcha = true;
                        return await this.SubmitEditWithErrorAsync(
                            model,
                            DirectoryManager.Web.Services.Implementations.SubmissionDraftThrottle.BusyMessage);
                    }
                }

                if (submissionModel.PaymentToken == Guid.Empty)
                {
                    submissionModel.PaymentToken = Guid.NewGuid();
                }

                var createdSub = await this.submissionRepository.CreateAsync(submissionModel);
                submissionId = createdSub.SubmissionId;
                draftToken = createdSub.PaymentToken;
                this.RememberDraft(createdSub.SubmissionId);
            }
            else
            {
                var existingSubmission = await this.submissionRepository.GetByIdAsync(submissionId.Value);

                if (existingSubmission == null)
                {
                    return this.BadRequest(Constants.StringConstants.SubmissionDoesNotExist);
                }

                // The posted SubmissionId is untrusted: only this session's own draft may be
                // overwritten, and never a submission that has already been sent for review.
                if (existingSubmission.SubmissionStatus != SubmissionStatus.Preview)
                {
                    return this.BadRequest(Constants.StringConstants.SubmissionAlreadySubmitted);
                }

                if (!this.OwnsDraft(existingSubmission.SubmissionId))
                {
                    return this.BadRequest(DraftNotYoursMessage);
                }

                submissionModel.DirectoryEntryId ??= existingSubmission.DirectoryEntryId;
                await this.KeepCurrentStatusIfUnsetAsync(submissionModel);
                await this.ProtectListingFieldsAsync(submissionModel);
                await this.ReadmitRemovedListingAsync(submissionModel);
                await this.UpdateSubmission(submissionModel, existingSubmission);
                draftToken = existingSubmission.PaymentToken;
            }

            return this.RedirectToAction(
                "Preview",
                "Submission",
                new
                {
                    token = draftToken
                });
        }

        private async Task SyncAdditionalLinksAsync(int directoryEntryId, List<string> relatedLinks, CancellationToken ct)
        {
            // normalize again (defensive)
            var normalized = (relatedLinks ?? new List<string>())
                .Select(x => (x ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxLinks) // uses your controller const MaxLinks
                .ToList();

            // optional: safety validate (you already validate earlier)
            normalized = normalized
                .Where(UrlHelper.IsValidUrl)
                .ToList();

            // simplest + correct with your repo:
            // delete all existing, then insert current set in order
            await this.additionalLinkRepo.DeleteByDirectoryEntryIdAsync(directoryEntryId, ct);

            if (normalized.Count == 0)
            {
                return;
            }

            var models = normalized
                .Select((url, index) => new AdditionalLink
                {
                    DirectoryEntryId = directoryEntryId,
                    Link = url,
                    SortOrder = index + 1
                })
                .ToList();

            // ✅ If you added CreateManyAsync:
            await this.additionalLinkRepo.CreateManyAsync(models, ct);

            // ---- If you DID NOT add CreateManyAsync, use this instead ----
            // foreach (var m in models)
            // {
            //     await this.additionalLinkRepo.CreateAsync(m, ct);
            // }
        }

        // Deposit guarantees: delete-all then recreate from the submission's guarantee list.
        private async Task SyncGuaranteesAsync(int directoryEntryId, IEnumerable<GuaranteeItem>? guarantees, CancellationToken ct = default)
        {
            await this.guaranteeRepo.DeleteByDirectoryEntryIdAsync(directoryEntryId, ct);

            var normalized = (guarantees ?? Enumerable.Empty<GuaranteeItem>())
                .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Link) && g.Amount > 0)
                .Select(g => new GuaranteeItem { Link = (g.Link ?? string.Empty).Trim(), Amount = g.Amount, Currency = g.Currency })
                .Take(IntegerConstants.MaxGuarantees)
                .ToList();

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

        private async Task PopulateCountryDropDownList(object? selectedId = null)
        {
            // Get the dictionary of countries from the helper.
            var countries = CountryHelper.GetCountries();

            // Order and materialize into a new dictionary
            countries = countries
                .OrderBy(x => x.Value)
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

            // Build a list of SelectListItem from the dictionary.
            var list = countries.Select(c => new SelectListItem
            {
                Value = c.Key,
                Text = c.Value
            }).ToList();

            // Insert default option at the top.
            list.Insert(0, new SelectListItem { Value = "", Text = StringConstants.SelectText });
            this.ViewBag.CountryCode = new SelectList(list, "Value", "Text", selectedId);
            await Task.CompletedTask; // For async signature compliance.
        }

        /* =========================================================
   Helpers (keep in SubmissionController)
   ========================================================= */

        private static List<string> NormalizeRelatedLinks(List<string>? relatedLinks, int max)
        {
            return (relatedLinks ?? new List<string>())
                .Select(x => (x ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .ToList();
        }

        private void ValidateRelatedLinks(List<string> normalizedRelated)
        {
            for (int i = 0; i < normalizedRelated.Count; i++)
            {
                if (!UrlHelper.IsValidUrl(normalizedRelated[i]))
                {
                    this.ModelState.AddModelError(string.Empty, $"Related link {i + 1} is not a valid URL.");
                }
            }
        }

        private bool TryApplyFoundedDate(
            Submission model,
            string? foundedYear,
            string? foundedMonth,
            string? foundedDay,
            out DateOnly? foundedDate)
        {
            foundedDate = null;

            if (!TryParseFoundedDateParts(foundedYear, foundedMonth, foundedDay, out var parsed, out var err))
            {
                this.ModelState.AddModelError("FoundedYear", err!);
                return false;
            }

            foundedDate = parsed;
            model.FoundedDate = parsed; // keep it on the posted model for redisplay
            return true;
        }

        private async Task<IActionResult> ReturnInvalidReviewAsync(
            Submission model,
            int[] selectedTagIds,
            List<string> normalizedRelated)
        {
            if (this.ViewBag.StatusBeforeQuickApprove is SubmissionStatus statusBeforeQuickApprove)
            {
                model.SubmissionStatus = statusBeforeQuickApprove;
            }

            await this.LoadDropDowns(model.Processor, CancellationToken.None);
            await this.SetSelectSubCategoryViewBag();
            await this.LoadAllTagsForCheckboxesAsync();

            this.ViewBag.SelectedTagIds = (selectedTagIds ?? Array.Empty<int>())
                .Where(x => x > 0)
                .ToHashSet();

            // keep values on model so the form stays filled
            model.RelatedLinks = normalizedRelated;

            return this.View(model);
        }

        private static int[] NormalizeSelectedTagIds(int[] selectedTagIds)
        {
            return (selectedTagIds ?? Array.Empty<int>())
                .Where(x => x > 0)
                .Distinct()
                .ToArray();
        }

        private static void ApplyReviewEditsToSubmission(
            Submission submission,
            Submission postedModel,
            int[] selectedTagIds,
            List<string> normalizedRelated,
            DateOnly? foundedDate)
        {
            // typed tags are suggestions only
            submission.Tags = postedModel.Tags?.Trim();

            // checkbox tags = real tags
            submission.SelectedTagIdsCsv = selectedTagIds.Length == 0
                ? null
                : string.Join(",", selectedTagIds);

            // persist related links on submission itself
            submission.RelatedLinks = normalizedRelated;

            submission.FoundedDate = foundedDate;

            // Keep the admin's edits on the submission too (every field below is on the review
            // form), so saving without approving doesn't lose them and an approved submission
            // records exactly what was published.
            submission.Name = postedModel.Name;
            submission.Link = postedModel.Link;
            submission.Link2 = postedModel.Link2;
            submission.Link3 = postedModel.Link3;
            submission.ProofLink = postedModel.ProofLink;
            submission.VideoLink = postedModel.VideoLink;
            submission.SourceCodeLink = postedModel.SourceCodeLink;
            submission.Description = postedModel.Description;
            submission.StreetAddress = postedModel.StreetAddress;
            submission.City = postedModel.City;
            submission.StateRegion = postedModel.StateRegion;
            submission.PostalCode = postedModel.PostalCode;
            submission.Processor = postedModel.Processor;
            submission.Note = postedModel.Note;
            submission.PgpKey = postedModel.PgpKey;
            submission.NoteToAdmin = postedModel.NoteToAdmin;
            submission.Email = postedModel.Email;
            submission.Messenger = postedModel.Messenger;
            submission.Social = postedModel.Social;
            submission.SubCategoryId = postedModel.SubCategoryId;
            submission.SuggestedSubCategory = postedModel.SuggestedSubCategory;
            submission.DirectoryStatus = postedModel.DirectoryStatus;
        }

        private async Task ApproveIfNeededAsync(
            Submission submission,
            Submission postedModel,
            int[] selectedTagIds,
            List<string> normalizedRelated,
            CancellationToken ct)
        {
            bool isApproving =
                submission.SubmissionStatus == SubmissionStatus.Pending &&
                postedModel.SubmissionStatus == SubmissionStatus.Approved;

            if (!isApproving)
            {
                return;
            }

            // An approval that has started must finish. The admin's browser or the CDN can drop a
            // slow request; with the request's token the listing was updated and the remaining
            // steps were then cancelled, so the submission stayed Pending and every retry repeated
            // it (submission 10423, 2026-12-25). Nothing below is tied to the request any more.
            ct = CancellationToken.None;

            if (postedModel.SubCategoryId == null || postedModel.SubCategoryId == 0)
            {
                // keep same behavior you had
                throw new Exception("Submission does not have a subcategory");

                // or: return this.BadRequest(new { Error = "Submission does not have a subcategory" });
            }

            // Pages an edited listing is on BEFORE approval (old subcategory/tags/country/key).
            var pagesBefore = postedModel.DirectoryEntryId is int existingId && this.staticPublish != null
                ? await this.staticPublish.PathsForEntryAsync(existingId, ct)
                : null;

            int entryId = await this.UpsertDirectoryEntryForApprovalAsync(postedModel);

            // Link the submission to the listing it created/updated.
            submission.DirectoryEntryId = entryId;

            // ✅ SYNC ADDITIONAL LINKS ON LISTING (from submission)
            await this.SyncAdditionalLinksAsync(entryId, normalizedRelated, ct);

            // ✅ SYNC TAGS ON LISTING (checkboxes only)
            await this.SyncEntryTagsAsync(entryId, selectedTagIds);

            this.ClearCachedItems();
            if (this.staticPublish != null)
            {
                await this.staticPublish.EnqueueForEntryAsync(
                    entryId,
                    (pagesBefore == null ? "submission approved (new listing): " : "submission approved (edit): ") + postedModel.Name,
                    pagesBefore,
                    ct);
            }
        }

        private async Task<int> UpsertDirectoryEntryForApprovalAsync(Submission postedModel)
        {
            if (postedModel.DirectoryEntryId == null)
            {
                // A previous approve may have created the listing and then failed before the
                // submission was saved. The link is unique, so creating it again would fail on
                // every retry: finish the approval against that listing instead.
                var alreadyCreated = await this.directoryEntryRepository
                    .GetByLinkAsync((postedModel.Link ?? string.Empty).Trim());
                if (alreadyCreated != null)
                {
                    postedModel.DirectoryEntryId = alreadyCreated.DirectoryEntryId;
                    await this.UpdateDirectoryEntry(postedModel);
                    return alreadyCreated.DirectoryEntryId;
                }

                await this.CreateDirectoryEntry(postedModel);

                var created = await this.directoryEntryRepository
                    .GetByLinkAsync((postedModel.Link ?? string.Empty).Trim());

                return created?.DirectoryEntryId
                    ?? throw new Exception("Failed to locate newly created entry");
            }

            await this.UpdateDirectoryEntry(postedModel);
            return postedModel.DirectoryEntryId.Value;
        }

        /// <summary>The selected tag ids that still exist (deleted tags are dropped, duplicates removed).</summary>
        /// <returns>Ids safe to link to a listing.</returns>
        internal static HashSet<int> KeepExistingTagIds(IEnumerable<int>? selectedTagIds, IEnumerable<int> liveTagIds)
        {
            var live = liveTagIds.ToHashSet();
            return (selectedTagIds ?? Enumerable.Empty<int>()).Where(live.Contains).ToHashSet();
        }

        private async Task SyncEntryTagsAsync(int entryId, int[] selectedTagIds)
        {
            var existingTags = await this.entryTagRepo.GetTagsForEntryAsync(entryId);
            var existingIds = existingTags.Select(t => t.TagId).ToHashSet();

            // A tag can be deleted after a submission was written (the two JavaScript tags were, on
            // 2026-11-08). Its id is still in the old submission; saving it breaks the approval
            // half-way with a foreign-key error (submission 8525, 2026-11-18). Skip ids that are gone.
            var liveTagIds = (await this.tagRepo.ListAllAsync()).Select(t => t.TagId);
            var selectedIds = KeepExistingTagIds(selectedTagIds, liveTagIds);

            foreach (var oldId in existingIds.Except(selectedIds))
            {
                await this.entryTagRepo.RemoveTagAsync(entryId, oldId);
            }

            foreach (var newId in selectedIds.Except(existingIds))
            {
                await this.entryTagRepo.AssignTagAsync(entryId, newId);
            }
        }

        // A submitter who leaves "Keep current status" selected posts no status. For an edit of an
        // existing listing that must mean "unchanged", so a Verified listing is never downgraded
        // to Admitted unless the submitter explicitly picks Admitted.
        /// <summary>
        /// A public edit of an existing listing keeps the listing's status and PGP key: those are
        /// admin decisions / the owner's identity (see <see cref="SubmissionProtectedFields"/>).
        /// Signed-in admins are not restricted.
        /// </summary>
        private async Task ProtectListingFieldsAsync(Submission submissionModel)
        {
            if (this.User.IsAdmin() || submissionModel.DirectoryEntryId is not int entryId)
            {
                return;
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(entryId);
            if (entry != null)
            {
                SubmissionProtectedFields.KeepProtected(submissionModel, entry);
            }
        }

        /// <summary>
        /// A site that was removed and is submitted again is a request to list it again. The
        /// submission then proposes Admitted, so approving it puts the listing back; left alone it
        /// would keep the Removed status and stay hidden after approval. Only Removed is lifted:
        /// Scam and Questionable listings keep their status, and an admin's own choice is untouched.
        /// The change shows on the review screen as "Status changes from Removed to Admitted".
        /// </summary>
        private async Task ReadmitRemovedListingAsync(Submission submissionModel)
        {
            if (this.User.IsAdmin() || submissionModel.DirectoryEntryId is not int entryId)
            {
                return;
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(entryId);
            if (SubmissionProtectedFields.ShouldReadmit(entry))
            {
                submissionModel.DirectoryStatus = DirectoryStatus.Admitted;
            }
        }

        private async Task KeepCurrentStatusIfUnsetAsync(Submission submissionModel)
        {
            if (submissionModel.DirectoryEntryId is not int entryId ||
                (submissionModel.DirectoryStatus != null && submissionModel.DirectoryStatus != DirectoryStatus.Unknown))
            {
                return;
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(entryId);
            if (entry != null)
            {
                submissionModel.DirectoryStatus = entry.DirectoryStatus;
            }
        }

        private async Task AssignExistingProperties(Submission submissionModel, int existingDirectoryEntryId)
        {
            var existingDirectoryEntry = await this.directoryEntryRepository.GetByIdAsync(existingDirectoryEntryId);

            if (existingDirectoryEntry != null)
            {
                // they are submitting a listing that is an override, not an edit, copy the status from the existing listing
                submissionModel.DirectoryStatus = existingDirectoryEntry.DirectoryStatus;
                submissionModel.KycPolicy = existingDirectoryEntry.KycPolicy;
                submissionModel.Liquidity = existingDirectoryEntry.Liquidity;
                submissionModel.RateType = existingDirectoryEntry.RateType;
                submissionModel.SiteJavaScript = existingDirectoryEntry.SiteJavaScript;
                submissionModel.RestrictedCountries = existingDirectoryEntry.RestrictedCountries;
                submissionModel.VpnPolicy = existingDirectoryEntry.VpnPolicy;
                submissionModel.TorPolicy = existingDirectoryEntry.TorPolicy;
                submissionModel.OtherRestrictions = existingDirectoryEntry.OtherRestrictions;

                var existingGuarantees = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(existingDirectoryEntry.DirectoryEntryId);
                submissionModel.Guarantees = existingGuarantees
                    .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
                    .ToList();
                submissionModel.Contacts = await this.EntryContactsAsync(existingDirectoryEntry.DirectoryEntryId);
            }
        }

        private async Task LoadDropDowns(string? selectedProcessor = null, CancellationToken ct = default)
        {
            await this.LoadSubCategories();
            await this.PopulateCountryDropDownList();
            await this.LoadProcessorDropDownAsync(selectedProcessor, ct);
        }

        private async Task CreateDirectoryEntry(Submission model)
        {
            if (model.SubCategoryId == null)
            {
                throw new NullReferenceException(nameof(model.SubCategoryId));
            }

            var status = (DirectoryStatus)(model.DirectoryStatus == null ? DirectoryStatus.Admitted : model.DirectoryStatus);

            var entry = new DirectoryEntry
            {
                DirectoryEntryKey = StringHelpers.UrlKey(model.Name ?? string.Empty),
                Name = (model.Name ?? string.Empty).Trim(),
                Link = (model.Link ?? string.Empty).Trim(),
                Link2 = model.Link2?.Trim(),
                Link3 = model.Link3?.Trim(),
                Description = ListingText.CleanListingText(model.Description?.Trim()),
                StreetAddress = PostalAddress.Clean(model.StreetAddress),
                City = PostalAddress.Clean(model.City),
                StateRegion = PostalAddress.Clean(model.StateRegion),
                PostalCode = PostalAddress.Clean(model.PostalCode),
                Processor = model.Processor?.Trim(),
                Note = ListingText.CleanListingText(model.Note?.Trim()),
                Email = model.Email?.Trim(),
                Messenger = model.Messenger?.Trim(),
                Social = model.Social?.Trim(),
                DirectoryStatus = status,
                SubCategoryId = model.SubCategoryId.Value,
                CreatedByUserId = this.userManager.GetUserId(this.User) ?? string.Empty,
                CountryCode = model.CountryCode,
                KycPolicy = model.KycPolicy,
                Liquidity = model.Liquidity,
                RateType = model.RateType,
                SiteJavaScript = model.SiteJavaScript,
                RestrictedCountries = ListingRestrictions.NormalizeCountries(model.RestrictedCountries),
                VpnPolicy = model.VpnPolicy,
                TorPolicy = model.TorPolicy,
                OtherRestrictions = ListingRestrictions.CleanOther(model.OtherRestrictions),
                PgpKey = model.PgpKey?.Trim(),
                ProofLink = model.ProofLink?.Trim(),
                VideoLink = model.VideoLink?.Trim(),
                SourceCodeLink = model.SourceCodeLink?.Trim(),
                FoundedDate = model.FoundedDate
                    ?? await this.LookupFoundedDateAsync(new[] { model.Link, model.Link2, model.Link3, model.SourceCodeLink }, CancellationToken.None, budgetSeconds: 4),
            };

            await this.directoryEntryRepository.CreateAsync(entry);
            await this.SyncGuaranteesAsync(entry.DirectoryEntryId, model.Guarantees);
            await this.SaveEntryContactsAsync(entry.DirectoryEntryId, model);
        }

        private async Task UpdateDirectoryEntry(Submission model)
        {
            if (model.DirectoryEntryId == null)
            {
                return;
            }

            if (model.SubCategoryId == null)
            {
                throw new NullReferenceException(nameof(model.SubCategoryId));
            }

            var existing = await this.directoryEntryRepository.GetByIdAsync(model.DirectoryEntryId.Value) ??
                                    throw new Exception("Submission has a directory entry id, but the entry does not exist.");
            existing.DirectoryEntryKey = StringHelpers.UrlKey(model.Name ?? string.Empty).UrlKey();
            existing.Name = (model.Name ?? string.Empty).Trim();
            existing.Link = (model.Link ?? string.Empty).Trim();
            existing.Link2 = model.Link2?.Trim();
            existing.Link3 = model.Link3?.Trim();
            existing.Description = ListingText.CleanListingText(model.Description?.Trim());
            existing.StreetAddress = PostalAddress.Clean(model.StreetAddress);
            existing.City = PostalAddress.Clean(model.City);
            existing.StateRegion = PostalAddress.Clean(model.StateRegion);
            existing.PostalCode = PostalAddress.Clean(model.PostalCode);
            existing.Processor = model.Processor?.Trim();
            existing.Note = ListingText.CleanListingText(model.Note?.Trim());
            existing.Email = model.Email?.Trim();
            existing.Messenger = model.Messenger?.Trim();
            existing.Social = model.Social?.Trim();
            existing.CountryCode = model.CountryCode;
            existing.KycPolicy = model.KycPolicy;
            existing.Liquidity = model.Liquidity;
            existing.RateType = model.RateType;
            existing.SiteJavaScript = model.SiteJavaScript;
            existing.RestrictedCountries = ListingRestrictions.NormalizeCountries(model.RestrictedCountries);
            existing.VpnPolicy = model.VpnPolicy;
            existing.TorPolicy = model.TorPolicy;
            existing.OtherRestrictions = ListingRestrictions.CleanOther(model.OtherRestrictions);
            existing.PgpKey = model.PgpKey?.Trim();
            existing.ProofLink = model.ProofLink?.Trim();
            existing.SourceCodeLink = model.SourceCodeLink?.Trim();
            existing.VideoLink = model.VideoLink?.Trim();
            existing.FoundedDate = model.FoundedDate ?? existing.FoundedDate
                ?? await this.LookupFoundedDateAsync(new[] { existing.Link, existing.Link2, existing.Link3, existing.SourceCodeLink }, CancellationToken.None, budgetSeconds: 4);

            if (model.DirectoryStatus != null)
            {
                existing.DirectoryStatus = model.DirectoryStatus.Value;
            }

            existing.SubCategoryId = model.SubCategoryId.Value;
            existing.UpdatedByUserId = this.userManager.GetUserId(this.User);

            await this.directoryEntryRepository.UpdateAsync(existing);
            await this.SyncGuaranteesAsync(existing.DirectoryEntryId, model.Guarantees);
            await this.SaveEntryContactsAsync(existing.DirectoryEntryId, model);

            // An additional subcategory can never equal the main one (the listing would show twice):
            // if this edit moved the main subcategory onto one of them, drop that additional row.
            if (this.additionalSubcategoryRepo != null)
            {
                await this.additionalSubcategoryRepo.RemoveAsync(existing.DirectoryEntryId, existing.SubCategoryId);
            }
        }

        private Submission FormatSubmissionRequest(SubmissionRequest model)
        {
            TryParseFoundedDateParts(model.FoundedYear, model.FoundedMonth, model.FoundedDay, out var foundedDate, out _);

            var relatedLinks = NormalizeLinks(
               new[] { model.RelatedLink1, model.RelatedLink2, model.RelatedLink3 },
               MaxLinks);

            var submission = new Submission
            {
                SubmissionStatus = SubmissionStatus.Preview,
                Name = (model.Name ?? string.Empty).Trim(),
                Link = (model.Link ?? string.Empty).Trim(),
                Link2 = (model.Link2 ?? string.Empty).Trim(),
                Link3 = (model.Link3 ?? string.Empty).Trim(),
                ProofLink = (model.ProofLink ?? string.Empty).Trim(),
                VideoLink = (model.VideoLink ?? string.Empty).Trim(),
                SourceCodeLink = (model.SourceCodeLink ?? string.Empty).Trim(),
                Description = (model.Description ?? string.Empty).Trim(),
                StreetAddress = (model.StreetAddress ?? string.Empty).Trim(),
                City = (model.City ?? string.Empty).Trim(),
                StateRegion = (model.StateRegion ?? string.Empty).Trim(),
                PostalCode = (model.PostalCode ?? string.Empty).Trim(),
                Processor = (model.Processor ?? string.Empty).Trim(),
                Note = (model.Note ?? string.Empty).Trim(),
                Email = (model.Email ?? string.Empty).Trim(),
                Messenger = (model.Messenger ?? string.Empty).Trim(),
                Social = (model.Social ?? string.Empty).Trim(),
                SuggestedSubCategory = (model.SuggestedSubCategory ?? string.Empty).Trim(),
                SubCategoryId = (model.SubCategoryId == 0) ? null : model.SubCategoryId,
                DirectoryEntryId = (model.DirectoryEntryId == 0) ? null : model.DirectoryEntryId,
                // The public form has no status field: a posted DirectoryStatus (e.g. Verified) from a
                // visitor is ignored, so a new listing can't publish itself as Verified via
                // "Approve suggested". Admins (signed in) may still set it. (Audit 2026-11-11.)
                DirectoryStatus = this.User.IsAdmin()
                    ? model.DirectoryStatus ?? DirectoryStatus.Unknown
                    : DirectoryStatus.Unknown,
                NoteToAdmin = model.NoteToAdmin,
                Tags = model.Tags?.Trim(),
                CountryCode = model.CountryCode,

                // Set by the directory from the linked policy page, never by the submitter.
                KycPolicy = this.User.IsAdmin() ? model.KycPolicy : null,
                KycPolicyUrl = string.IsNullOrWhiteSpace(model.KycPolicyUrl) ? null : model.KycPolicyUrl.Trim(),
                Liquidity = model.Liquidity,
                RateType = model.RateType,
                SiteJavaScript = model.SiteJavaScript,
                RestrictedCountries = ListingRestrictions.NormalizeCountries(model.RestrictedCountries),
                VpnPolicy = model.VpnPolicy,
                TorPolicy = model.TorPolicy,
                OtherRestrictions = ListingRestrictions.CleanOther(model.OtherRestrictions),
                Guarantees = model.Guarantees,
                Contacts = model.Contacts,
                PgpKey = (model.PgpKey ?? string.Empty).Trim(),
                SelectedTagIdsCsv = model.SelectedTagIdsCsv,
                FoundedDate = this.User.IsAdmin() ? foundedDate : null,
            };

            submission.RelatedLinks = relatedLinks;

            return submission;
        }

        private async Task LoadSubCategories()
        {
            var subCategories = (await this.subCategoryRepository.GetAllDtoAsync())
                .Where(sc => sc.IsEnabled)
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

        // Drafts are addressed by a sequential id, so the id alone must never grant access.
        // Each draft is tied to the browser session that created it (the same session the
        // captcha already relies on); signed-in admins may open any.
        private void RememberDraft(int submissionId)
        {
            var ids = this.ReadDraftIds();
            if (!ids.Contains(submissionId))
            {
                ids.Add(submissionId);
            }

            // Keep the most recent few; nobody edits dozens of drafts in one session.
            const int keep = 20;
            if (ids.Count > keep)
            {
                ids = ids.Skip(ids.Count - keep).ToList();
            }

            this.HttpContext.Session.SetString(DraftSessionKey, string.Join(',', ids));
        }

        private bool OwnsDraft(int submissionId) =>
            this.User.IsAdmin() || this.ReadDraftIds().Contains(submissionId);

        private List<int> ReadDraftIds() =>
            (this.HttpContext.Session.GetString(DraftSessionKey) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var id) ? id : 0)
                .Where(id => id > 0)
                .ToList();

        private async Task UpdateSubmission(Submission submissionModel, Submission existingSubmission)
        {
            existingSubmission.SubmissionStatus = submissionModel.SubmissionStatus;
            existingSubmission.StreetAddress = submissionModel.StreetAddress;
            existingSubmission.City = submissionModel.City;
            existingSubmission.StateRegion = submissionModel.StateRegion;
            existingSubmission.PostalCode = submissionModel.PostalCode;
            existingSubmission.DirectoryStatus = submissionModel.DirectoryStatus;
            existingSubmission.DirectoryEntryId = submissionModel.DirectoryEntryId;
            existingSubmission.Email = submissionModel.Email;
            existingSubmission.Messenger = submissionModel.Messenger;
            existingSubmission.Social = submissionModel.Social;
            existingSubmission.Description = submissionModel.Description;
            existingSubmission.Link = submissionModel.Link;
            existingSubmission.Link2 = submissionModel.Link2;
            existingSubmission.Link3 = submissionModel.Link3;
            existingSubmission.Name = submissionModel.Name;
            existingSubmission.Note = submissionModel.Note;
            existingSubmission.NoteToAdmin = submissionModel.NoteToAdmin;
            existingSubmission.Processor = submissionModel.Processor;
            existingSubmission.SubCategoryId = submissionModel.SubCategoryId;
            existingSubmission.SuggestedSubCategory = submissionModel.SuggestedSubCategory;
            existingSubmission.CountryCode = submissionModel.CountryCode;
            existingSubmission.KycPolicy = submissionModel.KycPolicy;
            existingSubmission.KycPolicyUrl = submissionModel.KycPolicyUrl;
            existingSubmission.Liquidity = submissionModel.Liquidity;
            existingSubmission.RateType = submissionModel.RateType;
            existingSubmission.SiteJavaScript = submissionModel.SiteJavaScript;
            existingSubmission.RestrictedCountries = submissionModel.RestrictedCountries;
            existingSubmission.VpnPolicy = submissionModel.VpnPolicy;
            existingSubmission.TorPolicy = submissionModel.TorPolicy;
            existingSubmission.OtherRestrictions = submissionModel.OtherRestrictions;
            existingSubmission.Guarantees = submissionModel.Guarantees;
            existingSubmission.Contacts = submissionModel.Contacts;
            existingSubmission.PgpKey = submissionModel.PgpKey;
            existingSubmission.ProofLink = submissionModel.ProofLink;
            existingSubmission.VideoLink = submissionModel.VideoLink;
            existingSubmission.SourceCodeLink = submissionModel.SourceCodeLink;
            existingSubmission.SelectedTagIdsCsv = submissionModel.SelectedTagIdsCsv;
            existingSubmission.RelatedLinks = submissionModel.RelatedLinks;
            existingSubmission.FoundedDate = submissionModel.FoundedDate;

            await this.submissionRepository.UpdateAsync(existingSubmission);
        }

        private async Task LoadProcessorDropDownAsync(string? selectedProcessorName = null, CancellationToken ct = default)
        {
            selectedProcessorName = (selectedProcessorName ?? string.Empty).Trim();

            var options = await this.processorRepo.ListOptionsAsync(ct);

            // Value=Name, Text=Name (because Submission.Processor is a string)
            var items = options
                .Select(o => new SelectListItem
                {
                    Value = o.Name,
                    Text = o.Name
                })
                .ToList();

            // ✅ Blank option
            items.Insert(0, new SelectListItem { Value = "", Text = "Select a processor" });

            // ✅ If the current model has a value that isn’t in the table, preserve it on redisplay
            if (!string.IsNullOrWhiteSpace(selectedProcessorName)
                && !items.Any(x => string.Equals(x.Value, selectedProcessorName, StringComparison.OrdinalIgnoreCase)))
            {
                items.Insert(1, new SelectListItem
                {
                    Value = selectedProcessorName,
                    Text = $"{selectedProcessorName} (custom)",
                    Selected = true
                });
            }

            // Mark selected
            foreach (var it in items)
            {
                it.Selected = !string.IsNullOrWhiteSpace(selectedProcessorName)
                    && string.Equals(it.Value, selectedProcessorName, StringComparison.OrdinalIgnoreCase);
            }

            this.ViewBag.ProcessorOptions = items;
        }

        private async Task LoadAllTagsForCheckboxesAsync()
        {
            var tags = await this.tagRepo.ListAllAsync();
            this.ViewBag.AllTags = tags
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new TagOptionVm { TagId = t.TagId, Name = t.Name })
                .ToList();
        }

        private async Task<bool> HasChangesAsync(SubmissionRequest model)
        {
            // Resolve the entry this submission targets. A "new" submission (no
            // DirectoryEntryId) whose link or name already matches a live entry is a
            // no-op duplicate — match it the same way the reviewer does and run the
            // change check against that entry, so an identical resubmission is dropped
            // rather than queued.
            var entryId = model.DirectoryEntryId ?? await this.GetExistingEntryAsync(model);

            if (entryId == null)
            {
                return true;
            }

            var existingEntry = await this.directoryEntryRepository.GetByIdAsync(entryId.Value);

            if (existingEntry == null)
            {
                return true;
            }

            TryParseFoundedDateParts(model.FoundedYear, model.FoundedMonth, model.FoundedDay, out var requestedFounded, out _);

            if (this.User.IsAdmin() && existingEntry.FoundedDate != requestedFounded)
            {
                return true;
            }

            static string Norm(string? s)
            {
                return (s ?? string.Empty).Trim();
            }

            static string NormCountry(string? s)
            {
                return (s ?? string.Empty).Trim().ToUpperInvariant();
            }

            static string NormPgp(string? s)
            {
                return (s ?? string.Empty).Trim();
            }

            if (!string.Equals(Norm(existingEntry.Email), Norm(model.Email), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Messenger), Norm(model.Messenger), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Social), Norm(model.Social), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Description), Norm(model.Description), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Link), Norm(model.Link), StringComparison.Ordinal))
            {
                return true;
            }

            // Tor / I2P / alternate links — unchanged meaning
            if (!string.Equals(Norm(existingEntry.Link2), Norm(model.Link2), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Link3), Norm(model.Link3), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.ProofLink), Norm(model.ProofLink), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.SourceCodeLink), Norm(model.SourceCodeLink), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.VideoLink), Norm(model.VideoLink), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.StreetAddress), Norm(model.StreetAddress), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.City), Norm(model.City), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.StateRegion), Norm(model.StateRegion), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.PostalCode), Norm(model.PostalCode), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Name), Norm(model.Name), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Note), Norm(model.Note), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(Norm(existingEntry.Processor), Norm(model.Processor), StringComparison.Ordinal))
            {
                return true;
            }

            var requestedSubCatId = (model.SubCategoryId.HasValue && model.SubCategoryId.Value > 0)
                ? model.SubCategoryId.Value
                : 0;

            if (existingEntry.SubCategoryId != requestedSubCatId)
            {
                return true;
            }

            // Suggested status — only count if explicitly set to a real value
            if (model.DirectoryStatus.HasValue && model.DirectoryStatus.Value != DirectoryStatus.Unknown)
            {
                if (existingEntry.DirectoryStatus != model.DirectoryStatus.Value)
                {
                    return true;
                }
            }

            // KYC policy: only an admin sets the label (null means "Not Stated"). A visitor asks for a
            // KYC change by linking the policy page, so a link on its own still queues a submission.
            if (!string.IsNullOrWhiteSpace(model.KycPolicyUrl)
                || (this.User.IsAdmin() && existingEntry.KycPolicy != model.KycPolicy))
            {
                return true;
            }

            if (existingEntry.Liquidity != model.Liquidity)
            {
                return true;
            }

            if (existingEntry.RateType != model.RateType)
            {
                return true;
            }

            if (existingEntry.SiteJavaScript != model.SiteJavaScript)
            {
                return true;
            }

            if (!string.Equals(
                    ListingRestrictions.NormalizeCountries(existingEntry.RestrictedCountries),
                    ListingRestrictions.NormalizeCountries(model.RestrictedCountries),
                    StringComparison.Ordinal)
                || existingEntry.VpnPolicy != model.VpnPolicy
                || existingEntry.TorPolicy != model.TorPolicy
                || !string.Equals(
                    ListingRestrictions.CleanOther(existingEntry.OtherRestrictions),
                    ListingRestrictions.CleanOther(model.OtherRestrictions),
                    StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(NormCountry(existingEntry.CountryCode), NormCountry(model.CountryCode), StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(NormPgp(existingEntry.PgpKey), NormPgp(model.PgpKey), StringComparison.Ordinal))
            {
                return true;
            }

            var selectedIds = ParseIdsCsv(model.SelectedTagIdsCsv);

            var existingTags = await this.entryTagRepo.GetTagsForEntryAsync(existingEntry.DirectoryEntryId);
            var existingIds = existingTags
                .Select(t => t.TagId)
                .ToHashSet();

            if (!existingIds.SetEquals(selectedIds))
            {
                return true;
            }

            // ----- Submission-only fields (not on DirectoryEntry) -----
            var incomingRelated = NormalizeLinks(
                new[] { model.RelatedLink1, model.RelatedLink2, model.RelatedLink3 },
                MaxLinks);

            // If editing an existing *preview submission*, compare against that submission’s stored related links.
            // If this is a brand new submission (no SubmissionId), then any provided related links count as a change.
            if (model.SubmissionId.HasValue && model.SubmissionId.Value > 0)
            {
                var existingSubmission = await this.submissionRepository.GetByIdAsync(model.SubmissionId.Value);
                var existingRelated = existingSubmission?.RelatedLinks ?? new List<string>();

                // compare as sets (order-insensitive)
                var incomingSet = incomingRelated.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var existingSet = existingRelated.ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (!incomingSet.SetEquals(existingSet))
                {
                    return true;
                }
            }
            else
            {
                if (incomingRelated.Count > 0)
                {
                    return true;
                }
            }

            if (!string.IsNullOrWhiteSpace(Norm(model.NoteToAdmin)))
            {
                return true;
            }

            // Free-text suggested tags are always new information for the reviewer.
            if (!string.IsNullOrWhiteSpace(Norm(model.Tags)))
            {
                return true;
            }

            // Deposit guarantees, compared as a set of (link, amount, currency) after the same
            // normalization the save applies (blank / zero-amount rows dropped).
            var existingGuarantees = await this.guaranteeRepo.GetByDirectoryEntryIdAsync(existingEntry.DirectoryEntryId);
            var existingGuaranteeKeys = existingGuarantees
                .Select(g => GuaranteeKey(g.Link, g.Amount, g.Currency))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var incomingGuaranteeKeys = (model.Guarantees ?? new List<GuaranteeItem>())
                .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Link) && g.Amount > 0)
                .Take(IntegerConstants.MaxGuarantees)
                .Select(g => GuaranteeKey(g.Link, g.Amount.GetValueOrDefault(), g.Currency))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (!incomingGuaranteeKeys.SetEquals(existingGuaranteeKeys))
            {
                return true;
            }

            if (!SameContacts(model.Contacts, await this.EntryContactsAsync(existingEntry.DirectoryEntryId)))
            {
                return true;
            }

            return false;

            static string GuaranteeKey(string? link, decimal amount, Currency currency) =>
                $"{(link ?? string.Empty).Trim()}|{amount.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture)}|{currency}";
        }
    }
}