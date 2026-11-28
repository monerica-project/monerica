using DirectoryManager.Web.Extensions;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Enums;
using DirectoryManager.DisplayFormatting.Helpers;
using DirectoryManager.DisplayFormatting.Models;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Controllers
{
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    public class SubCategoryController : BaseController
    {
        private readonly UserManager<ApplicationUser> userManager;
        private readonly ISubcategoryRepository subcategoryRepository;
        private readonly ICategoryRepository categoryRepository;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly IContentSnippetRepository contentSnippetRepository;
        private readonly IMemoryCache cache;
        private readonly IDirectoryEntryReviewRepository reviewRepository;

        public SubCategoryController(
            UserManager<ApplicationUser> userManager,
            ISubcategoryRepository subcategoryRepository,
            ICategoryRepository categoryRepository,
            IDirectoryEntryRepository directoryEntryRepository,
            IContentSnippetRepository contentSnippetRepository,
            IMemoryCache cache,
            IDirectoryEntryReviewRepository reviewRepository)
            : base(cache)
        {
            this.userManager = userManager;
            this.subcategoryRepository = subcategoryRepository;
            this.categoryRepository = categoryRepository;
            this.directoryEntryRepository = directoryEntryRepository;
            this.contentSnippetRepository = contentSnippetRepository;
            this.cache = cache;
            this.reviewRepository = reviewRepository;
        }

        [Route("subcategory/index")]
        [HttpGet]
        public async Task<IActionResult> Index(int? categoryId = null)
        {
            IEnumerable<SubcategoryDto> subCategories;

            if (categoryId.HasValue)
            {
                subCategories = await this.subcategoryRepository.GetAllDtoAsync();
                subCategories = subCategories.Where(sc => sc.CategoryId == categoryId.Value);
            }
            else
            {
                subCategories = await this.subcategoryRepository.GetAllDtoAsync();
            }

            this.ViewBag.Categories = await this.categoryRepository.GetAllAsync(); // For dropdown list

            return this.View(subCategories);
        }

        [Route("subcategory/create")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            this.ViewBag.Categories = await this.categoryRepository.GetAllAsync();

            // Pass a new Subcategory model to the view
            var model = new Subcategory();
            return this.View(model);
        }

        [Route("subcategory/create")]
        [HttpPost]
        public async Task<IActionResult> Create(Subcategory subCategory)
        {
            subCategory.CreatedByUserId = this.userManager.GetUserId(this.User) ?? string.Empty;
            subCategory.SubCategoryKey = StringHelpers.UrlKey(subCategory.Name);
            subCategory.Name = subCategory.Name.Trim();
            subCategory.Description = AdminHtmlInput.Clean(subCategory.Description);
            subCategory.Note = AdminHtmlInput.Clean(subCategory.Note);
            subCategory.MetaDescription = subCategory.MetaDescription?.Trim();
            subCategory.PageDetails = AdminHtmlInput.Clean(subCategory.PageDetails);
            subCategory.SeoTitle = string.IsNullOrWhiteSpace(subCategory.SeoTitle) ? null : subCategory.SeoTitle.Trim();
            subCategory.Heading = string.IsNullOrWhiteSpace(subCategory.Heading) ? null : subCategory.Heading.Trim();

            // (SubCategoryKey, CategoryId) is unique: pre-check so a duplicate is a validation
            // error on the form rather than a failed insert.
            if (await this.subcategoryRepository.KeyExistsAsync(subCategory.CategoryId, subCategory.SubCategoryKey))
            {
                this.ModelState.AddModelError(string.Empty, DuplicateKeyMessage(subCategory.SubCategoryKey));
                this.ViewBag.Categories = await this.categoryRepository.GetAllAsync();
                return this.View(subCategory);
            }

            try
            {
                await this.subcategoryRepository.CreateAsync(subCategory);
            }
            catch
            {
                return this.BadRequest("Can't create subcategory");
            }

            this.ClearCachedItems();
            await this.StaticPublish().RequestFullCrawlAsync("subcategory created");

            return this.RedirectToAction(nameof(this.Index));
        }

        [Route("subcategory/edit")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var subCategory = await this.subcategoryRepository.GetByIdAsync(id);
            if (subCategory == null)
            {
                return this.NotFound(); // Handle if the subcategory is not found
            }

            this.ViewBag.Categories = await this.categoryRepository.GetAllAsync();
            await this.SetFeaturableEntriesAsync(id);

            // Return the view with the subcategory model
            return this.View(subCategory);
        }

        [Route("subcategory/edit")]
        [HttpPost]
        public async Task<IActionResult> Edit(Subcategory subCategory)
        {
            var existingSubCategory = await this.subcategoryRepository.GetByIdAsync(subCategory.SubCategoryId);

            if (existingSubCategory == null)
            {
                return this.NotFound();
            }

            // The URL key is set once, at creation; a rename keeps the existing URL (a renamed
            // subcategory used to get a new key and its old, indexed URL 404'd). Only a move to
            // another category can collide, so check the existing key in the target category.
            var key = existingSubCategory.SubCategoryKey;
            if (await this.subcategoryRepository.KeyExistsAsync(subCategory.CategoryId, key, existingSubCategory.SubCategoryId))
            {
                this.ModelState.AddModelError(string.Empty, DuplicateKeyMessage(key));
                this.ViewBag.Categories = await this.categoryRepository.GetAllAsync();
                await this.SetFeaturableEntriesAsync(existingSubCategory.SubCategoryId);
                return this.View(subCategory);
            }

            existingSubCategory.Name = subCategory.Name.Trim();
            existingSubCategory.CategoryId = subCategory.CategoryId;
            existingSubCategory.Description = AdminHtmlInput.Clean(subCategory.Description);
            existingSubCategory.Note = AdminHtmlInput.Clean(subCategory.Note);
            existingSubCategory.UpdatedByUserId = this.userManager.GetUserId(this.User);
            existingSubCategory.MetaDescription = subCategory.MetaDescription?.Trim();
            existingSubCategory.PageDetails = AdminHtmlInput.Clean(subCategory.PageDetails);
            existingSubCategory.SeoTitle = string.IsNullOrWhiteSpace(subCategory.SeoTitle) ? null : subCategory.SeoTitle.Trim();
            existingSubCategory.Heading = string.IsNullOrWhiteSpace(subCategory.Heading) ? null : subCategory.Heading.Trim();
            existingSubCategory.IsEnabled = subCategory.IsEnabled;
            existingSubCategory.RequireReviewVerification = subCategory.RequireReviewVerification;
            existingSubCategory.SponsorshipDisabled = subCategory.SponsorshipDisabled;

            // Featured pick must be an Admitted/Verified listing in this subcategory (else cleared).
            var featurable = await this.directoryEntryRepository.GetFeaturableForSubcategoryAsync(existingSubCategory.SubCategoryId);
            existingSubCategory.FeaturedDirectoryEntryId =
                subCategory.FeaturedDirectoryEntryId.HasValue && featurable.Any(o => o.Id == subCategory.FeaturedDirectoryEntryId.Value)
                    ? subCategory.FeaturedDirectoryEntryId
                    : null;

            await this.subcategoryRepository.UpdateAsync(existingSubCategory);

            this.ClearCachedItems();
            await this.StaticPublish().RequestFullCrawlAsync("subcategory edited: " + existingSubCategory.Name);

            return this.RedirectToAction(nameof(this.Index));
        }

        [AllowAnonymous]
        [HttpGet("{categoryKey}/{subCategoryKey}")]
        [HttpGet("{categoryKey}/{subCategoryKey}/page/{page}")]
        public async Task<IActionResult> SubCategoryListings(string categoryKey, string subCategoryKey, int page = 1)
        {
            const int PageSize = IntegerConstants.MediumPageSize;

            var category = await this.categoryRepository.GetByKeyAsync(categoryKey);
            if (category == null || !category.IsEnabled)
            {
                return this.NotFound();
            }

            var subCategory = await this.subcategoryRepository.GetByCategoryIdAndKeyAsync(category.CategoryId, subCategoryKey);
            if (subCategory == null || !subCategory.IsEnabled) // retired subcategories 404
            {
                return this.NotFound();
            }

            // Out-of-range pagination pages 301 to page 1 (the site turns 404s into a soft-404
            // via UseStatusCodePagesWithRedirects, so a permanent redirect is the clean signal).
            // Reject page < 1 BEFORE querying (a negative OFFSET is a 500 on Postgres).
            if (page < 1)
            {
                return this.RedirectPermanent($"/{category.CategoryKey}/{subCategory.SubCategoryKey}");
            }

            var paged = await this.directoryEntryRepository.GetActiveEntriesBySubcategoryPagedAsync(
                subCategory.SubCategoryId, page, PageSize);

            var totalPages = PagingHelper.TotalPages(paged.TotalCount, PageSize);
            if (page > totalPages)
            {
                return this.RedirectPermanent($"/{category.CategoryKey}/{subCategory.SubCategoryKey}");
            }

            this.ViewBag.CategoryKey = category.CategoryKey;
            this.ViewBag.SubCategoryKey = subCategory.SubCategoryKey;
            this.ViewBag.CategoryName = category.Name;
            this.ViewBag.SubCategoryName = subCategory.Name;

            // When sponsorship is disabled for this subcategory, hide the "Advertise here" CTA
            // (buying is already blocked at checkout; this keeps the page consistent).
            this.ViewBag.SponsorshipDisabled = subCategory.SponsorshipDisabled;

            var link2Name = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.Link3Name);

            var viewModelList = ViewModelConverter.ConvertToViewModels(
                paged.Items.ToList(),
                DateDisplayOption.NotDisplayed,
                ItemDisplayType.SubcategorySponsor,
                link2Name.Content,
                link3Name.Content);

            // ✅ add rating summary fields
            await this.ApplyRatingsAsync(viewModelList);

            var vm = new CategorySubCategoriesViewModel
            {
                PageHeader = FormattingHelper.SubcategoryFormatting(category.Name, subCategory.Name),
                PageTitle = FormattingHelper.SubcategoryFormatting(category.Name, subCategory.Name),
                MetaDescription = subCategory.MetaDescription,
                SeoTitle = subCategory.SeoTitle,
                Heading = subCategory.Heading,
                PageDetails = subCategory.PageDetails,
                Note = subCategory.Note,
                SubCategoryId = subCategory.SubCategoryId,
                CategoryRelativePath = $"/{category.CategoryKey}",
                CategoryName = category.Name,
                SubcategoryName = subCategory.Name,
                SubCategoryKey = subCategory.SubCategoryKey,
                Category = category,

                // keep your existing paged for counts + pagination
                PagedEntries = paged,
                CurrentPage = page,
                PageSize = PageSize,

                // ✅ new: VMs that include AverageRating/ReviewCount
                EntryViewModels = viewModelList
            };

            this.SetCannonicalUrl(category.CategoryKey, subCategory.SubCategoryKey, page);
            return this.View("SubCategoryListings", vm);
        }

        // The canonical is built only from known route values (never the raw query string), so
        // tracking/junk parameters can't leak into it. Page 1 has no /page/N suffix.
        internal static string BuildSubcategoryCanonicalPath(string categoryKey, string subCategoryKey, int page)
        {
            var path = $"/{categoryKey}/{subCategoryKey}";
            return page > 1 ? $"{path}/page/{page}" : path;
        }

        private async Task SetFeaturableEntriesAsync(int subCategoryId)
        {
            this.ViewBag.FeaturableEntries = await this.directoryEntryRepository.GetFeaturableForSubcategoryAsync(subCategoryId);
            this.ViewBag.FeaturedScope = "subcategory";
        }

        private static string DuplicateKeyMessage(string key) =>
            $"Another subcategory in this category already uses the URL key \"{key}\". Choose a different name.";

        private async Task ApplyRatingsAsync(List<DirectoryEntryViewModel> items)
        {
            var ids = items.Select(x => x.DirectoryEntryId).Distinct().ToList();
            if (ids.Count == 0)
            {
                return;
            }

            // You already used "GetRatingSummariesAsync(ids)" pattern earlier
            var ratingMap = await this.reviewRepository.GetRatingSummariesAsync(ids);

            foreach (var item in items)
            {
                if (ratingMap.TryGetValue(item.DirectoryEntryId, out var rs) && rs.ReviewCount > 0)
                {
                    item.AverageRating = rs.AvgRating;
                    item.ReviewCount = rs.ReviewCount;
                    item.VerifiedOrderCount = rs.VerifiedOrderCount;
                }
                else
                {
                    item.AverageRating = null;
                    item.ReviewCount = 0;
                }
            }
        }

        private void SetCannonicalUrl(string categoryKey, string subCategoryKey, int page)
        {
            var canonicalDomainSnippet = this.contentSnippetRepository.Get(Data.Enums.SiteConfigSetting.CanonicalDomain);
            var canonicalDomainValue = canonicalDomainSnippet != null ? canonicalDomainSnippet.Content : string.Empty;
            var path = BuildSubcategoryCanonicalPath(categoryKey, subCategoryKey, page);

            if (!string.IsNullOrWhiteSpace(canonicalDomainValue))
            {
                // Normalize the canonical domain by ensuring it doesn't end with a '/'
                canonicalDomainValue = canonicalDomainValue.TrimEnd('/');

                this.PageMeta().CanonicalUrl = UrlHelper.NormalizeUrl($"{canonicalDomainValue}{path}");
            }
            else
            {
                // Fallback to the request host if no canonical domain is set
                var originalUrl = $"{this.Request.Scheme}://{this.Request.Host}{path}";
                this.PageMeta().CanonicalUrl = UrlHelper.NormalizeUrl(originalUrl);
            }
        }
    }
}