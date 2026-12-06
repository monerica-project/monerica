using DirectoryManager.Web.Extensions;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Helpers;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

public class DirectoryFilterController : Controller
{
    // Default page size and the allow-list a visitor may choose from.
    // Larger default + paging, per the card-grid redesign.
    private const int DefaultPageSize = 24;
    private static readonly int[] AllowedPageSizes = { 12, 24, 48, 96 };

    // Recommended default sort: top rated first, then everything else.
    private const DirectoryFilterSort DefaultSort = DirectoryFilterSort.TopRated;

    // cache durations (same everywhere)
    private static readonly TimeSpan CacheAbsolute = TimeSpan.FromHours(6);
    private static readonly TimeSpan CacheSliding = TimeSpan.FromHours(1);

    private readonly IDirectoryEntryRepository entryRepo;
    private readonly IDirectoryEntryReviewRepository entryReviewsRepo;
    private readonly ICategoryRepository categoryRepo;
    private readonly ISubcategoryRepository subcategoryRepo;
    private readonly ICacheService cacheService;
    private readonly ISponsoredListingRepository sponsoredListingRepository;
    private readonly IMemoryCache memoryCache;
    private readonly ITagRepository tagRepo;
    private readonly IDirectoryFilterLogRepository filterLogRepo;
    private readonly IDirectoryEntryAdditionalSubcategoryRepository additionalSubcategoryRepo;

    public DirectoryFilterController(
        IDirectoryEntryRepository entryRepo,
        IDirectoryEntryReviewRepository entryReviewsRepo,
        ICategoryRepository categoryRepo,
        ISubcategoryRepository subcategoryRepo,
        ITagRepository tagRepo,
        ICacheService cacheService,
        ISponsoredListingRepository sponsoredListingRepository,
        IMemoryCache memoryCache,
        IDirectoryFilterLogRepository filterLogRepo,
        IDirectoryEntryAdditionalSubcategoryRepository additionalSubcategoryRepo)
    {
        this.entryRepo = entryRepo;
        this.entryReviewsRepo = entryReviewsRepo;
        this.categoryRepo = categoryRepo;
        this.subcategoryRepo = subcategoryRepo;
        this.tagRepo = tagRepo;
        this.cacheService = cacheService;
        this.sponsoredListingRepository = sponsoredListingRepository;
        this.memoryCache = memoryCache;
        this.filterLogRepo = filterLogRepo;
        this.additionalSubcategoryRepo = additionalSubcategoryRepo;
    }

    [HttpGet("filter")]
    public async Task<IActionResult> Index([FromQuery] DirectoryFilterQuery filterQuery)
    {
        // Search text is "?q=" everywhere on the site (search page, admin lists, and here).
        // Old "?SearchTerm=" filter links 301 to the same address with "q".
        if (this.Request.Query.ContainsKey("SearchTerm"))
        {
            var kept = this.Request.Query
                .Where(kv => !string.Equals(kv.Key, "SearchTerm", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(kv.Key, "q", StringComparison.OrdinalIgnoreCase))
                .SelectMany(kv => kv.Value.Select(v => new KeyValuePair<string, string?>(kv.Key, v)));
            var legacyTerm = this.Request.Query["SearchTerm"].ToString();
            var target = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
                this.Request.Path.ToString(),
                kept.Append(new KeyValuePair<string, string?>("q", legacyTerm)));
            return this.RedirectPermanent(target);
        }

        // (The parameter is not named "q": a query key "q" would then be taken as the model prefix
        // and every other filter field would stop binding.)
        var q = filterQuery ?? new DirectoryFilterQuery();
        q.SearchTerm = this.Request.Query["q"].ToString() is { Length: > 0 } text ? text : null;

        NormalizeQuery(q);

        // wipe / sanitize tag filters if they don't match the selected category
        await this.SanitizeTagIdsForCategoryAsync(q);

        // Log what the visitor filtered by (no IP, no personal data) for the report.
        await this.LogFilterAsync(q);

        // active sponsors → let the repository pin them first under TopRated
        var activeSponsors = await this.sponsoredListingRepository.GetAllActiveSponsorsAsync();
        q.SponsoredEntryIds = new HashSet<int>(activeSponsors.Select(s => s.DirectoryEntryId));

        // core results
        var result = await this.entryRepo.FilterAsync(q);

        // Past the last page: send the visitor back to page 1 of the same filter instead of
        // rendering an empty 200 (same rule as the category/subcategory/tag pages).
        if (q.Page > PagingHelper.TotalPages(result.TotalCount, q.PageSize))
        {
            return this.Redirect(PagingRedirectHelper.FirstPageUrl("/filter", this.Request.Query));
        }

        // link labels (used in both view models + sponsor models)
        var (link2Name, link3Name) = await this.GetLinkLabelsAsync();

        // convert result items into VMs
        var vmList = ConvertItemsToViewModels(result, link2Name, link3Name);

        // rating summaries for this page only
        await this.ApplyRatingsAsync(vmList);

        // sponsor flagging (+ optional pinning depending on sort)
        vmList = await this.ApplySponsorsAndOrderAsync(vmList, q.Sort);

        // dropdown options
        var countryOptions = await this.GetCountryOptionsAsync();
        var categoryOptions = await this.GetCategoryOptionsAsync();
        var categoryTagOptions = await this.GetCategoryTagOptionsAsync(q.CategoryId);
        var subCategoryOptions = await this.GetSubCategoryOptionsAsync(q.CategoryId);

        // sponsor block models for the filter page
        var (categorySponsorModel, subcategorySponsorModel) =
            await this.GetSponsorModelsAsync(q, link2Name, link3Name);

        var vm = BuildViewModel(
            q,
            result.TotalCount,
            vmList,
            countryOptions,
            categoryOptions,
            subCategoryOptions,
            categoryTagOptions,
            categorySponsorModel,
            subcategorySponsorModel);

        vm.PopularPicks = await this.GetPopularPicksAsync();
        vm.IsExchangeContext = await this.IsExchangeCategoryAsync(q.CategoryId);

        this.PageMeta().Title = "Directory Filter";
        return this.View(vm);
    }

    // What people search for most (site search + filter logs, Nov 2026), as one-click shortcuts.
    // Resolved by subcategory key so a fork without one of these simply skips that chip.
    private static readonly (string Label, string SubKey, bool CategoryOnly)[] PopularPickKeys =
    {
        ("VPS & hosting", "vps-and-dedicated-server-providers", false),
        ("SMS & phone numbers", "sms-verification-and-virtual-numbers", false),
        ("eSIMs", "esims-and-sim-cards", false),
        ("Domains", "domain-registration-and-dns-services", false),
        ("VPNs & proxies", "outside-14-eyes", true),
        ("Email", "email-providers-forwarders", false),
        ("AI services", "ai-services", false),
        ("Instant swaps", "instant-swaps", false),
        ("Gift cards", "gift-cards", false),
        ("Gambling", "gambling", false),
    };

    private async Task<List<(string Label, int CategoryId, int? SubCategoryId)>> GetPopularPicksAsync()
    {
        var subs = (await this.subcategoryRepo.GetAllDtoAsync()).Where(s => s.IsEnabled).ToList();
        var picks = new List<(string Label, int CategoryId, int? SubCategoryId)>();
        foreach (var (label, key, categoryOnly) in PopularPickKeys)
        {
            var s = subs.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (s != null)
            {
                picks.Add((label, s.CategoryId, categoryOnly ? null : s.SubcategoryId));
            }
        }

        return picks;
    }

    // Liquidity and rate type only mean something for exchanges.
    private async Task<bool> IsExchangeCategoryAsync(int? categoryId)
    {
        if (categoryId is not int id)
        {
            return false;
        }

        var subs = await this.subcategoryRepo.GetAllDtoAsync();
        var name = subs.FirstOrDefault(s => s.CategoryId == id)?.CategoryName ?? string.Empty;
        return name.Contains("exchange", StringComparison.OrdinalIgnoreCase);
    }

    // -------------------------
    // Query normalization
    // -------------------------
    private const int MaxSearchTermLength = 100;
    private const int MaxPage = 100000;

    private static void NormalizeQuery(DirectoryFilterQuery q)
    {
        // Page size: accept a value from the allow-list, otherwise default.
        q.PageSize = AllowedPageSizes.Contains(q.PageSize) ? q.PageSize : DefaultPageSize;

        if (q.Page < 1)
        {
            q.Page = 1;
        }

        // if querystring has an invalid Sort value, fall back to the default.
        if (!Enum.IsDefined(typeof(DirectoryFilterSort), q.Sort))
        {
            q.Sort = DefaultSort;
            q.Page = 1;
        }

        // Only publicly listed statuses may be requested: never Removed/Unknown entries.
        q.Statuses = q.Statuses?
            .Where(s => s is DirectoryStatus.Verified or DirectoryStatus.Admitted or DirectoryStatus.Questionable or DirectoryStatus.Scam)
            .Distinct()
            .ToList();

        if (q.SearchTerm is { Length: > MaxSearchTermLength })
        {
            q.SearchTerm = q.SearchTerm.Substring(0, MaxSearchTermLength);
        }

        // Guard the Skip() arithmetic against absurd page numbers.
        if (q.Page > MaxPage)
        {
            q.Page = MaxPage;
        }

        // Default statuses if none selected
        if (q.Statuses is null || q.Statuses.Count == 0)
        {
            q.Statuses = new List<DirectoryStatus>
            {
                DirectoryStatus.Verified,
                DirectoryStatus.Admitted
            };
        }
    }

    // -------------------------
    // Snippets
    // -------------------------
    private async Task<(string link2Name, string link3Name)> GetLinkLabelsAsync()
    {
        var link2Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link2Name);
        var link3Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link3Name);
        return (link2Name, link3Name);
    }

    // -------------------------
    // View model conversion
    // -------------------------
    private static List<DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel> ConvertItemsToViewModels(
        PagedResult<DirectoryEntry> result,
        string link2Name,
        string link3Name)
    {
        return ViewModelConverter.ConvertToViewModels(
            result.Items.ToList(),
            DirectoryManager.DisplayFormatting.Enums.DateDisplayOption.NotDisplayed,
            DirectoryManager.DisplayFormatting.Enums.ItemDisplayType.SearchResult,
            link2Name,
            link3Name);
    }

    // -------------------------
    // Ratings
    // -------------------------
    private async Task ApplyRatingsAsync(List<DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel> items)
    {
        var ids = items.Select(x => x.DirectoryEntryId).Distinct().ToList();
        var ratingMap = await this.entryReviewsRepo.GetRatingSummariesAsync(ids);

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

    // -------------------------
    // Sponsors (flag always; pin only for non-trust sorts)
    // -------------------------
    private async Task<List<DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel>> ApplySponsorsAndOrderAsync(
        List<DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel> items,
        DirectoryFilterSort sort)
    {
        var allSponsors = await this.sponsoredListingRepository.GetAllActiveSponsorsAsync();
        var sponsorIds = new HashSet<int>(allSponsors.Select(s => s.DirectoryEntryId));

        foreach (var item in items)
        {
            item.IsSponsored = sponsorIds.Contains(item.DirectoryEntryId);
        }

        // The default "Top rated" sort ranks purely by trust score — sponsored
        // entries are styled but NOT pinned, so leave the repository order intact.
        if (sort == DirectoryFilterSort.TopRated)
        {
            return items;
        }

        // Other sorts keep sponsors floated to the top of the page.
        return items.Where(e => e.IsSponsored).Concat(items.Where(e => !e.IsSponsored)).ToList();
    }

    // -------------------------
    // Options: Countries (cached)
    // -------------------------
    private async Task<List<(string Code, string Name)>> GetCountryOptionsAsync()
    {
        return await this.memoryCache.GetOrCreateAsync(
            StringConstants.ActiveCountriesCacheName,
            async cacheEntry =>
            {
                SetCachePolicy(cacheEntry, StringConstants.PrefixDirectoryFilter);

                var existingCodes = await this.entryRepo.ListActiveCountryCodesAsync();
                var allCountries = DirectoryManager.Utilities.Helpers.CountryHelper.GetCountries(); // ISO2 -> name

                return existingCodes
                    .Where(code => allCountries.ContainsKey(code))
                    .Select(code => (Code: code, Name: allCountries[code]))
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }) ?? new List<(string Code, string Name)>();
    }

    // -------------------------
    // Options: Categories (cached)
    // -------------------------
    private async Task<List<IdNameOption>> GetCategoryOptionsAsync()
    {
        return await this.memoryCache.GetOrCreateAsync(
            StringConstants.ActiveCategoriesCacheName,
            async cacheEntry =>
            {
                SetCachePolicy(cacheEntry, StringConstants.PrefixActiveCategories);

                var activeCategories = await this.categoryRepo.GetActiveCategoriesAsync();

                return activeCategories
                    .Select(c => new IdNameOption { Id = c.CategoryId, Name = c.Name })
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }) ?? new List<IdNameOption>();
    }

    // -------------------------
    // Options: Tags in selected category (cached per categoryId)
    // -------------------------
    private async Task<List<IdNameOption>> GetCategoryTagOptionsAsync(int? categoryId)
    {
        // No category selected => show every tag that applies to an active entry,
        // so a visitor can filter by tag alone.
        if (!(categoryId is > 0))
        {
            return await this.GetAllActiveTagOptionsAsync();
        }

        int catId = categoryId.Value;
        string tagCacheKey = StringConstants.ActiveTagsByCategoryCachePrefix + catId;

        return await this.memoryCache.GetOrCreateAsync(
            tagCacheKey,
            async cacheEntry =>
            {
                SetCachePolicy(cacheEntry, StringConstants.PrefixActiveTagsByCat);

                var tags = await this.tagRepo.ListTagsForCategoryAsync(catId);

                return tags
                    .Select(t => new IdNameOption { Id = t.TagId, Name = t.Name })
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }) ?? new List<IdNameOption>();
    }

    // -------------------------
    // Options: All tags on active entries (cached, no category)
    // -------------------------
    private async Task<List<IdNameOption>> GetAllActiveTagOptionsAsync()
    {
        return await this.memoryCache.GetOrCreateAsync(
            StringConstants.ActiveTagsAllCacheName,
            async cacheEntry =>
            {
                SetCachePolicy(cacheEntry, StringConstants.PrefixActiveTagsByCat);

                var tags = await this.tagRepo.ListActiveTagsAsync();

                return tags
                    .Select(t => new IdNameOption { Id = t.TagId, Name = t.Name })
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }) ?? new List<IdNameOption>();
    }

    // -------------------------
    // Options: Subcategories for selected category (cached per categoryId)
    // -------------------------
    private async Task<List<IdNameOption>> GetSubCategoryOptionsAsync(int? categoryId)
    {
        if (!(categoryId is > 0))
        {
            return new List<IdNameOption>();
        }

        int catId = categoryId.Value;
        string subcatCacheKey = StringConstants.ActiveSubcategoriesByCategoryCachePrefix + catId;

        return await this.memoryCache.GetOrCreateAsync(
            subcatCacheKey,
            async cacheEntry =>
            {
                SetCachePolicy(cacheEntry, StringConstants.PrefixActiveSubcats);

                var activeSubcats = await this.subcategoryRepo.GetActiveSubcategoriesAsync(catId);

                return activeSubcats
                    .Select(sc => new IdNameOption { Id = sc.SubCategoryId, Name = sc.Name })
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }) ?? new List<IdNameOption>();
    }

    // -------------------------
    // A sponsor whose sponsorship is for one of its ADDITIONAL subcategories shows that
    // subcategory's name/links/description.
    private async Task<DirectoryEntry> AsShownInSubcategoryAsync(DirectoryEntry entry, int subCategoryId)
    {
        if (entry.SubCategoryId == subCategoryId)
        {
            return entry;
        }

        var altHere = (await this.additionalSubcategoryRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId))
            .FirstOrDefault(a => a.SubCategoryId == subCategoryId);
        return altHere?.ApplyTo(entry) ?? entry;
    }

    // Sponsor models for filter page
    // -------------------------
    private async Task<(CategorySponsorModel? category, SubcategorySponsorModel? subcategory)> GetSponsorModelsAsync(
        DirectoryFilterQuery q,
        string link2Name,
        string link3Name)
    {
        CategorySponsorModel? categorySponsorModel = null;
        SubcategorySponsorModel? subcategorySponsorModel = null;

        if (q.SubCategoryId is > 0)
        {
            int subId = q.SubCategoryId.Value;

            var subCategorySponsors = await this.sponsoredListingRepository.GetSponsoredListingsForSubCategory(subId);
            var subSponsor = subCategorySponsors.FirstOrDefault();

            int totalActiveInSub = await this.entryRepo.CountBySubcategoryAsync(subId);
            var subcategory = await this.subcategoryRepo.GetByIdAsync(subId);

            subcategorySponsorModel = new SubcategorySponsorModel
            {
                SubCategoryId = subId,
                TotalActiveSubCategoryListings = totalActiveInSub,

                // Hide the "Advertise here" CTA when this subcategory can't buy sponsorship.
                SponsorshipDisabled = subcategory?.SponsorshipDisabled == true,
                DirectoryEntry = (subSponsor?.DirectoryEntry != null)
                    ? BuildSponsorEntryVm(await this.AsShownInSubcategoryAsync(subSponsor.DirectoryEntry, subId), link2Name, link3Name)
                    : null
            };
        }
        else if (q.CategoryId is > 0)
        {
            int catId = q.CategoryId.Value;

            var categorySponsors = await this.sponsoredListingRepository.GetActiveSponsorsByTypeAsync(SponsorshipType.CategorySponsor);

            var catSponsor = categorySponsors.FirstOrDefault(s =>
                (s.CategoryId ?? s.DirectoryEntry?.SubCategory?.CategoryId) == catId);

            int totalActiveInCat = await this.entryRepo.CountByCategoryAsync(catId);

            categorySponsorModel = new CategorySponsorModel
            {
                CategoryId = catId,
                TotalActiveCategoryListings = totalActiveInCat,
                DirectoryEntry = (catSponsor?.DirectoryEntry != null)
                    ? BuildSponsorEntryVm(
                        catSponsor.SubCategoryId is int catSponsorSubId
                            ? await this.AsShownInSubcategoryAsync(catSponsor.DirectoryEntry, catSponsorSubId)
                            : catSponsor.DirectoryEntry,
                        link2Name,
                        link3Name)
                    : null
            };
        }

        return (categorySponsorModel, subcategorySponsorModel);
    }

    private static DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel BuildSponsorEntryVm(
        DirectoryEntry e,
        string link2Name,
        string link3Name)
    {
        string itemPath = UrlBuilder.ListingPath(e.DirectoryEntryKey);

        return new DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel
        {
            DateOption = DirectoryManager.DisplayFormatting.Enums.DateDisplayOption.NotDisplayed,
            LinkType = DirectoryManager.DisplayFormatting.Enums.LinkType.ListingPage,
            ItemPath = itemPath,

            DirectoryEntryKey = e.DirectoryEntryKey,

            CreateDate = e.CreateDate,
            UpdateDate = e.UpdateDate,

            Link = e.Link,
            LinkA = e.LinkA,

            Link2 = e.Link2,
            Link2A = e.Link2A,

            Link3 = e.Link3,
            Link3A = e.Link3A,

            Link2Name = link2Name,
            Link3Name = link3Name,

            Name = e.Name,
            Description = e.Description,

            DirectoryEntryId = e.DirectoryEntryId,
            DirectoryStatus = e.DirectoryStatus,
            DirectoryBadge = e.DirectoryBadge,
            KycPolicy = e.KycPolicy,
            Liquidity = e.Liquidity,
            RateType = e.RateType,
            SiteJavaScript = e.SiteJavaScript,
            Cloudflare = e.Cloudflare,

            CountryCode = e.CountryCode,
            StreetAddress = e.StreetAddress,
            City = e.City,
            StateRegion = e.StateRegion,
            PostalCode = e.PostalCode,
            Note = e.Note,
            Processor = e.Processor,

            SubCategory = e.SubCategory,
            SubCategoryId = e.SubCategoryId,

            IsSponsored = true,
            DisplayAsSponsoredItem = false
        };
    }

    // -------------------------
    // Cache helper
    // -------------------------
    private static void SetCachePolicy(ICacheEntry cacheEntry, string prefix)
    {
        cacheEntry.AbsoluteExpirationRelativeToNow = CacheAbsolute;
        cacheEntry.SlidingExpiration = CacheSliding;
        cacheEntry.AddExpirationToken(CachePrefixManager.GetToken(prefix));
    }

    // -------------------------
    // View model creation
    // -------------------------
    private static DirectoryFilterViewModel BuildViewModel(
        DirectoryFilterQuery q,
        int totalCount,
        List<DirectoryManager.DisplayFormatting.Models.DirectoryEntryViewModel> entries,
        List<(string Code, string Name)> countryOptions,
        List<IdNameOption> categoryOptions,
        List<IdNameOption> subCategoryOptions,
        List<IdNameOption> categoryTagOptions,
        CategorySponsorModel? categorySponsorModel,
        SubcategorySponsorModel? subcategorySponsorModel)
    {
        return new DirectoryFilterViewModel
        {
            Query = q,
            TotalCount = totalCount,
            Entries = entries,

            CountryOptions = countryOptions,
            CategoryOptions = categoryOptions,
            SubCategoryOptions = subCategoryOptions,

            CategoryTagOptions = categoryTagOptions,

            CategorySponsorModel = categorySponsorModel,
            SubcategorySponsorModel = subcategorySponsorModel,

            AllStatuses = new List<DirectoryStatus>
            {
                DirectoryStatus.Verified,
                DirectoryStatus.Admitted,
                DirectoryStatus.Questionable,
                DirectoryStatus.Scam
            },

            AllKycPolicies = new List<KycPolicy>
            {
                KycPolicy.NotStated,
                KycPolicy.GuaranteedNoKyc,
                KycPolicy.RareKyc,
                KycPolicy.ShotgunKyc,
                KycPolicy.MandatoryKyc,
                KycPolicy.VariesByProvider
            },

            AllLiquidities = LiquidityExtensions.Filterable.ToList(),

            PageSizeOptions = AllowedPageSizes.ToList()
        };
    }

    // -------------------------
    // Tag sanitizer
    // -------------------------
    // Records what the visitor filtered by (decoded to names in the admin report).
    // No IP address or any personal data is stored. Only logs non-default filters.
    private async Task LogFilterAsync(DirectoryFilterQuery q)
    {
        try
        {
            bool any = q.CategoryId.HasValue
                || q.SubCategoryId.HasValue
                || (q.TagIds is { Count: > 0 })
                || !string.IsNullOrWhiteSpace(q.SearchTerm)
                || !string.IsNullOrWhiteSpace(q.Country)
                || q.HasVideo || q.HasTor || q.HasI2p
                || (q.Statuses is { Count: > 0 })
                || (q.KycPolicies is { Count: > 0 })
                || (q.Liquidities is { Count: > 0 })
                || (q.RateTypes is { Count: > 0 })
                || (q.SiteJavaScripts is { Count: > 0 })
                || (q.Cloudflares is { Count: > 0 })
                || q.VerifiedOrders;

            if (!any)
            {
                return; // skip bare/default directory loads
            }

            await this.filterLogRepo.CreateAsync(new DirectoryFilterLog
            {
                CategoryId = q.CategoryId,
                SubCategoryId = q.SubCategoryId,
                TagIds = q.TagIds is { Count: > 0 } ? string.Join(",", q.TagIds) : null,
                SearchTerm = string.IsNullOrWhiteSpace(q.SearchTerm) ? null : q.SearchTerm.Trim(),
                CountryCode = string.IsNullOrWhiteSpace(q.Country) ? null : q.Country.Trim(),
                Statuses = q.Statuses is { Count: > 0 } ? string.Join(",", q.Statuses) : null,
                HasVideo = q.HasVideo,
                HasTor = q.HasTor,
                HasI2p = q.HasI2p,
                Page = q.Page,
                KycPolicies = q.KycPolicies is { Count: > 0 } ? string.Join(",", q.KycPolicies) : null,
                Liquidities = q.Liquidities is { Count: > 0 } ? string.Join(",", q.Liquidities) : null,
                RateTypes = q.RateTypes is { Count: > 0 } ? string.Join(",", q.RateTypes) : null,
                VerifiedOrders = q.VerifiedOrders,
                Sort = q.Sort.ToString(),
            });
        }
        catch
        {
            // logging must never break the directory page
        }
    }

    private async Task SanitizeTagIdsForCategoryAsync(DirectoryFilterQuery q)
    {
        if (q.TagIds is null || q.TagIds.Count == 0)
        {
            return;
        }

        HashSet<int> allowedIds;

        if (q.CategoryId is > 0)
        {
            int catId = q.CategoryId.Value;
            string idCacheKey = StringConstants.ActiveTagIdsByCategoryCachePrefix + catId;

            allowedIds = await this.memoryCache.GetOrCreateAsync(
                idCacheKey,
                async cacheEntry =>
                {
                    SetCachePolicy(cacheEntry, StringConstants.PrefixActiveTagIdsByCat);

                    var tags = await this.tagRepo.ListTagsForCategoryAsync(catId);
                    return tags.Select(t => t.TagId).ToHashSet();
                }) ?? new HashSet<int>();
        }
        else
        {
            // No category selected: allow any tag attached to an active entry.
            allowedIds = await this.memoryCache.GetOrCreateAsync(
                StringConstants.ActiveTagIdsAllCacheName,
                async cacheEntry =>
                {
                    SetCachePolicy(cacheEntry, StringConstants.PrefixActiveTagsByCat);

                    var tags = await this.tagRepo.ListActiveTagsAsync();
                    return tags.Select(t => t.TagId).ToHashSet();
                }) ?? new HashSet<int>();
        }

        var cleaned = q.TagIds
            .Where(id => id > 0 && allowedIds.Contains(id))
            .Distinct()
            .ToList();

        if (cleaned.Count != q.TagIds.Count)
        {
            q.TagIds = cleaned;
            q.Page = 1;
        }
    }
}