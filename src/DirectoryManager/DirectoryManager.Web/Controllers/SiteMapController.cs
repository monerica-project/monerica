using DirectoryManager.Web.Extensions;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Helpers;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Enums;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace DirectoryManager.Web.Controllers
{
    public class SiteMapController : Controller
    {
        private readonly ICacheService cacheService;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly ICategoryRepository categoryRepository;
        private readonly ISubcategoryRepository subCategoryRepository;
        private readonly IContentSnippetRepository contentSnippetRepository;
        private readonly ISponsoredListingInvoiceRepository sponsoredListingInvoiceRepository;
        private readonly ISponsoredListingRepository sponsoredListingRepository;
        private readonly IDirectoryEntrySelectionRepository directoryEntrySelectionRepository;
        private readonly ITagRepository tagRepository;
        private readonly IDirectoryEntryReviewRepository directoryEntryReviewRepository;
        private readonly IDirectoryEntryReviewCommentRepository directoryEntryReviewCommentRepository;
        private readonly ISponsoredListingOpeningNotificationRepository waitlistRepository;

        public SiteMapController(
            ICacheService cacheService,
            IDirectoryEntryRepository directoryEntryRepository,
            ICategoryRepository categoryRepository,
            ISubcategoryRepository subCategoryRepository,
            IContentSnippetRepository contentSnippetRepository,
            ISponsoredListingInvoiceRepository sponsoredListingInvoiceRepository,
            ISponsoredListingRepository sponsoredListingRepository,
            IDirectoryEntrySelectionRepository directoryEntrySelectionRepository,
            ITagRepository tagRepository,
            IDirectoryEntryReviewRepository directoryEntryReviewRepository,
            IDirectoryEntryReviewCommentRepository directoryEntryReviewCommentRepository,
            ISponsoredListingOpeningNotificationRepository waitlistRepository)
        {
            this.cacheService = cacheService;
            this.directoryEntryRepository = directoryEntryRepository;
            this.categoryRepository = categoryRepository;
            this.subCategoryRepository = subCategoryRepository;
            this.contentSnippetRepository = contentSnippetRepository;
            this.sponsoredListingInvoiceRepository = sponsoredListingInvoiceRepository;
            this.sponsoredListingRepository = sponsoredListingRepository;
            this.directoryEntrySelectionRepository = directoryEntrySelectionRepository;
            this.tagRepository = tagRepository;
            this.directoryEntryReviewRepository = directoryEntryReviewRepository;
            this.directoryEntryReviewCommentRepository = directoryEntryReviewCommentRepository;
            this.waitlistRepository = waitlistRepository;
        }

        [Route("sitemap_index.xml")]
        public IActionResult SiteMapIndex()
        {
            return this.RedirectPermanent("~/sitemap.xml");
        }

        [Route("sitemap.xml")]
        public async Task<IActionResult> IndexAsync()
        {
            // -------------------------------------------------------
            // 1) Site-wide last modified (small, cheap queries)
            // -------------------------------------------------------
            var lastDirectoryEntryDate = this.directoryEntryRepository.GetLastRevisionDate();
            var lastContentSnippetUpdate = this.contentSnippetRepository.GetLastUpdateDate();
            var lastPaidInvoiceUpdate = this.sponsoredListingInvoiceRepository.GetLastPaidInvoiceUpdateDate();
            var nextAdExpiration = await this.sponsoredListingRepository.GetNextExpirationDateAsync();
            var lastSponsorExpiration = await this.sponsoredListingRepository.GetLastSponsorExpirationDateAsync();

            var mostRecentUpdateDate = this.GetLatestUpdateDate(
                lastDirectoryEntryDate,
                lastContentSnippetUpdate,
                lastPaidInvoiceUpdate,
                nextAdExpiration,
                lastSponsorExpiration);

            // Homepage selections only show on the homepage, but they count toward the site-wide
            // date so a selection change still advances the sitemap max (and refreshes the mirror).
            var lastFeaturedDate = await this.directoryEntrySelectionRepository.GetMostRecentModifiedDateAsync();
            if (lastFeaturedDate > mostRecentUpdateDate && lastFeaturedDate <= DateTime.UtcNow)
            {
                mostRecentUpdateDate = lastFeaturedDate;
            }

            // A deploy changes the templates of every page, so the running build's time counts as a
            // site-wide change: the sitemap max advances and the static mirror re-crawls all pages
            // after each deploy (before, template-only deploys never reached the mirror).
            var deployedUtc = DeployedAtUtc();
            if (deployedUtc > mostRecentUpdateDate && deployedUtc <= DateTime.UtcNow)
            {
                mostRecentUpdateDate = deployedUtc;
            }

            var lastSponsoredListingChange = await this.sponsoredListingRepository.GetLastChangeDateForMainSponsorAsync();
            if (lastSponsoredListingChange.HasValue && lastSponsoredListingChange.Value > mostRecentUpdateDate)
            {
                mostRecentUpdateDate = lastSponsoredListingChange.Value;
            }

            // Any sponsorship change of any type (bought, edited, started, ended) shows on the
            // /sponsors page and the sponsor ticker on every page, so it advances the site-wide date
            // and the static mirror re-copies the pages.
            var lastAnySponsorChange = await this.sponsoredListingRepository.GetLastAnySponsorChangeUtcAsync();
            if (lastAnySponsorChange.HasValue && lastAnySponsorChange.Value > mostRecentUpdateDate)
            {
                mostRecentUpdateDate = lastAnySponsorChange.Value;
            }

            // The Main Sponsors box ("Join Waitlist (N waiting)") is on the homepage and every listing
            // page, so a waitlist join/leave counts as a site-wide change: it moves the newest
            // <lastmod>, which tells the static-site syncer to re-copy the pages.
            var lastWaitlistChange = await this.waitlistRepository.GetLastWaitlistChangeUtcAsync();
            if (lastWaitlistChange.HasValue && lastWaitlistChange.Value > mostRecentUpdateDate && lastWaitlistChange.Value <= DateTime.UtcNow)
            {
                mostRecentUpdateDate = lastWaitlistChange.Value;
            }

            // The "New" label (NewListingRule) ends at 00:00 UTC on the day a listing turns 90 days
            // old. Pages that showed it change at that moment without any edit, so the latest such
            // moment counts as a site-wide change: the sitemap max <lastmod> moves to that midnight
            // and the static mirror re-copies its pages once that day (at most one extra crawl per
            // day, only on days when a label ends).
            var nowUtc = DateTime.UtcNow;
            var entries = await this.directoryEntryRepository.GetSitemapEntriesAsync(CancellationToken.None);
            var latestNewLabelEnd = NewListingRule.LatestEndAtOrBefore(
                entries.Select(e => (e.CreateDate, e.DirectoryStatus)),
                nowUtc);
            if (latestNewLabelEnd.HasValue && latestNewLabelEnd.Value > mostRecentUpdateDate)
            {
                mostRecentUpdateDate = latestNewLabelEnd.Value;
            }

            // -------------------------------------------------------
            // 2) Reviews + Replies (MINIMAL dictionaries only)
            // -------------------------------------------------------
            // ✅ Combined: approved review COUNT + LAST(modified) by entry
            var approvedReviewStatsByEntry =
                await this.directoryEntryReviewRepository.GetApprovedReviewStatsByEntryAsync(CancellationToken.None);

            // ✅ Approved reply/comment LAST(modified) by entry
            var latestApprovedReplyByEntry =
                await this.directoryEntryReviewCommentRepository.GetApprovedReplyLastModifiedByEntryAsync(CancellationToken.None);

            // bump site-wide date if reviews/replies are newer
            if (approvedReviewStatsByEntry.Count > 0)
            {
                var latestApprovedReviewDate = approvedReviewStatsByEntry.Values.Max(x => x.Last);
                if (latestApprovedReviewDate > mostRecentUpdateDate)
                {
                    mostRecentUpdateDate = latestApprovedReviewDate;
                }
            }

            if (latestApprovedReplyByEntry.Count > 0)
            {
                var latestApprovedReplyDate = latestApprovedReplyByEntry.Values.Max();
                if (latestApprovedReplyDate > mostRecentUpdateDate)
                {
                    mostRecentUpdateDate = latestApprovedReplyDate;
                }
            }

            // -------------------------------------------------------
            // 3) Build sitemap
            // -------------------------------------------------------
            // Each URL carries its OWN last-modified date (a listing's edit or newest review, a
            // subcategory's newest listing change, ...). The homepage carries the site-wide
            // newest change (it shows sponsors, newest listings and reviews), so the sitemap's
            // MAX <lastmod> still advances on every change. The static mirror (GitSiteSyncer)
            // relies on exactly that: when the max <lastmod> moves it re-crawls EVERY page, so
            // shared chrome (sidebar counts, sponsor ticker) stays fresh on all pages.
            var siteMapHelper = new SiteMapHelper();
            var domain = WebRequestHelper.GetCurrentDomain(this.HttpContext).TrimEnd('/');
            var listingsLastMod = OrFallback(
                new[] { lastDirectoryEntryDate, latestNewLabelEnd ?? DateTime.MinValue }.Max(),
                mostRecentUpdateDate);
            var snippetsLastMod = OrFallback(lastContentSnippetUpdate ?? DateTime.MinValue, mostRecentUpdateDate);

            await this.AddTags(listingsLastMod, siteMapHelper, domain);

            // Root
            siteMapHelper.AddUrl(
                WebRequestHelper.GetCurrentDomain(this.HttpContext),
                mostRecentUpdateDate,
                ChangeFrequency.Daily,
                1.0);

            await this.AddNewestPagesAsync(listingsLastMod, siteMapHelper, domain);
            await this.AddPagesAsync(snippetsLastMod, listingsLastMod, mostRecentUpdateDate, siteMapHelper);

            // Trust pages: the verification explainer is a template (changes with a deploy); the
            // reviews page changes with every approved review or reply; the incidents page with
            // listing changes (status) and approved reviews.
            var latestReviewActivity = new[]
            {
                approvedReviewStatsByEntry.Count > 0 ? approvedReviewStatsByEntry.Values.Max(x => x.Last) : DateTime.MinValue,
                latestApprovedReplyByEntry.Count > 0 ? latestApprovedReplyByEntry.Values.Max() : DateTime.MinValue,
            }.Max();
            siteMapHelper.AddUrl(
                $"{domain}/{HowWeVerifyController.PagePath}",
                OrFallback(deployedUtc, snippetsLastMod),
                ChangeFrequency.Monthly,
                0.5);
            siteMapHelper.AddUrl(
                $"{domain}/{PublicReviewsController.PagePath}",
                OrFallback(latestReviewActivity, mostRecentUpdateDate),
                ChangeFrequency.Daily,
                0.6);
            siteMapHelper.AddUrl(
                $"{domain}/{IncidentsController.PagePath}",
                OrFallback(new[] { lastDirectoryEntryDate, latestReviewActivity }.Max(), mostRecentUpdateDate),
                ChangeFrequency.Daily,
                0.5);

            var categories = await this.categoryRepository.GetActiveCategoriesAsync();
            var subcategoryEntryCounts = await this.directoryEntryRepository.GetSubcategoryEntryCountsAsync();
            var categoryEntryCounts = await this.directoryEntryRepository.GetCategoryEntryCountsAsync();

            var allCategoriesLastModified = await this.categoryRepository.GetAllCategoriesLastChangeDatesAsync();
            var allSubcategoriesLastModified = await this.subCategoryRepository.GetAllSubCategoriesLastChangeDatesAsync();
            var allSubCategoriesItemsLastModified = await this.directoryEntryRepository.GetLastModifiedDatesBySubCategoryAsync();

            // A subcategory page (and its category page) changed when one of its listings lost the "New" label.
            foreach (var group in entries.GroupBy(e => e.SubCategoryId))
            {
                var labelEnd = NewListingRule.LatestEndAtOrBefore(group.Select(e => (e.CreateDate, e.DirectoryStatus)), nowUtc);
                if (labelEnd.HasValue
                    && (!allSubCategoriesItemsLastModified.TryGetValue(group.Key, out var itemsMod) || labelEnd.Value > itemsMod))
                {
                    allSubCategoriesItemsLastModified[group.Key] = labelEnd.Value;
                }
            }

            var allSubcategoryAds = await this.sponsoredListingRepository.GetLastChangeDatesBySubcategoryAsync();
            var allCategoryAds = await this.sponsoredListingRepository.GetLastChangeDatesByCategoryAsync();

            foreach (var category in categories)
            {
                await this.AddCategoryPages(
                    mostRecentUpdateDate,
                    siteMapHelper,
                    allCategoriesLastModified,
                    allSubcategoriesLastModified,
                    allSubCategoriesItemsLastModified,
                    allSubcategoryAds,
                    allCategoryAds,
                    subcategoryEntryCounts,
                    categoryEntryCounts,
                    domain,
                    category);
            }

            // -------------------------------------------------------
            // 4) Listing pages (+ paginated review pages) MINIMAL entries only
            // -------------------------------------------------------
            foreach (var entry in entries)
            {
                // Truly per listing: its own create/edit date, newest approved review or reply,
                // and the day its "New" label ended.
                var labelEnd = NewListingRule.EndsUtc(entry.CreateDate);
                var baseLastMod = new[]
                {
                    entry.CreateDate,
                    entry.UpdateDate ?? entry.CreateDate,
                    NewListingRule.IsEligibleStatus(entry.DirectoryStatus) && labelEnd <= nowUtc ? labelEnd : DateTime.MinValue,
                }.Max();

                var reviewLastMod = approvedReviewStatsByEntry.TryGetValue(entry.DirectoryEntryId, out var stats)
                    ? stats.Last
                    : DateTime.MinValue;

                var replyLastMod = latestApprovedReplyByEntry.TryGetValue(entry.DirectoryEntryId, out var cdt)
                    ? cdt
                    : DateTime.MinValue;

                var directoryItemLastMod = new[] { baseLastMod, reviewLastMod, replyLastMod }.Max();

                var listingPath = UrlBuilder.ListingPath(entry.DirectoryEntryKey);
                var listingUrl = $"{domain}{listingPath}";

                // Base listing URL
                siteMapHelper.AddUrl(
                    listingUrl,
                    directoryItemLastMod,
                    ChangeFrequency.Weekly,
                    0.7);

                // Paginated listing review pages: /site/{key}/page/{p}
                // Paged by the SAME count as the profile (approved crowd reviews, excluding pinned
                // official reviews) so the sitemap never lists a page that 301s back.
                if (approvedReviewStatsByEntry.TryGetValue(entry.DirectoryEntryId, out var st)
                    && st.PagedCount > IntegerConstants.ReviewsPageSize)
                {
                    int totalPages = (int)Math.Ceiling(st.PagedCount / (double)IntegerConstants.ReviewsPageSize);

                    for (int p = 2; p <= totalPages; p++)
                    {
                        siteMapHelper.AddUrl(
                            $"{domain}{listingPath}/page/{p}",
                            directoryItemLastMod,
                            ChangeFrequency.Weekly,
                            0.3);
                    }
                }
            }

            // -------------------------------------------------------
            // 5) Countries (MINIMAL counts only)
            // -------------------------------------------------------
            var countryCounts = await this.directoryEntryRepository.GetActiveCountryCountsForSitemapAsync(CancellationToken.None);

            this.AddCountriesToSitemap(
                siteMapHelper,
                domain,
                countryCounts,
                listingsLastMod);

            var xml = siteMapHelper.GenerateXml();
            return this.Content(xml, "text/xml");
        }

        // ==========================================================
        // HTML sitemap page (your existing behavior)
        // ==========================================================
        [Route("sitemap")]
        public async Task<IActionResult> SiteMap()
        {
            var model = new HtmlSiteMapModel();

            var categories = await this.categoryRepository.GetActiveCategoriesAsync();

            foreach (var category in categories)
            {
                var categoryPages = new SectionPage()
                {
                    AnchorText = category.Name,
                    CanonicalUrl = string.Format(
                        "{0}/{1}",
                        WebRequestHelper.GetCurrentDomain(this.HttpContext),
                        category.CategoryKey),
                };

                var subCategories = await this.subCategoryRepository.GetActiveSubcategoriesAsync(category.CategoryId);

                foreach (var subCategory in subCategories)
                {
                    categoryPages.ChildPages.Add(new SectionPage()
                    {
                        AnchorText = subCategory.Name,
                        CanonicalUrl = string.Format(
                            "{0}/{1}/{2}",
                            WebRequestHelper.GetCurrentDomain(this.HttpContext),
                            category.CategoryKey,
                            subCategory.SubCategoryKey),
                    });
                }

                model.SectionPages.Add(categoryPages);
            }

            var canonicalDomain = await this.cacheService.GetSnippetAsync(SiteConfigSetting.CanonicalDomain);
            this.PageMeta().CanonicalUrl = UrlBuilder.CombineUrl(canonicalDomain, "sitemap");
            return this.View("Index", model);
        }

        // ==========================================================
        // TAGS
        // ==========================================================
        private async Task AddTags(DateTime mostRecentUpdateDate, SiteMapHelper siteMapHelper, string domain)
        {
            var tagPageSize = IntegerConstants.MaxPageSize;
            var tagsWithInfo = await this.tagRepository.ListTagsWithSitemapInfoAsync();

            foreach (var tag in tagsWithInfo)
            {
                int totalPages = (int)Math.Ceiling((double)tag.EntryCount / tagPageSize);

                for (int i = 1; i <= totalPages; i++)
                {
                    string url = i == 1
                        ? $"{domain}/tagged/{tag.Slug}"
                        : $"{domain}/tagged/{tag.Slug}/page/{i}";

                    var lastMod = OrFallback(tag.LastModified, mostRecentUpdateDate);

                    siteMapHelper.AddUrl(
                        url,
                        lastMod,
                        ChangeFrequency.Weekly,
                        i == 1 ? 0.5 : 0.3);
                }
            }

            // The /tagged index (and its pages) changes when any tag does.
            var date = tagsWithInfo.Count > 0
                ? OrFallback(tagsWithInfo.Max(t => t.LastModified), mostRecentUpdateDate)
                : mostRecentUpdateDate;
            int pageSize = IntegerConstants.MaxPageSize;

            var pagedResult = await this.tagRepository.ListTagsWithCountsPagedAsync(1, int.MaxValue).ConfigureAwait(false);

            int totalTags = pagedResult.TotalCount;
            int tagIndexPages = (totalTags + pageSize - 1) / pageSize;

            for (int page = 1; page <= tagIndexPages; page++)
            {
                string url = page == 1
                    ? $"{domain}/tagged"
                    : $"{domain}/tagged/page/{page}";

                siteMapHelper.AddUrl(
                    url,
                    date,
                    ChangeFrequency.Monthly,
                    page == 1 ? 0.3 : 0.2);
            }
        }

        // ==========================================================
        // CATEGORIES + SUBCATEGORIES
        // ==========================================================
        private async Task AddCategoryPages(
            DateTime mostRecentUpdateDate,
            SiteMapHelper siteMapHelper,
            Dictionary<int, DateTime> allCategoriesLastModified,
            Dictionary<int, DateTime> allSubcategoriesLastModified,
            Dictionary<int, DateTime> allSubCategoriesItemsLastModified,
            Dictionary<int, DateTime> allSubCategoryAds,
            Dictionary<int, DateTime> allCategoryAds,
            Dictionary<int, int> subcategoryEntryCounts,
            Dictionary<int, int> categoryEntryCounts,
            string domain,
            DirectoryManager.Data.Models.Category category)
        {
            var lastChangeToCategory = allCategoriesLastModified.TryGetValue(category.CategoryId, out var categoryMod)
                ? categoryMod
                : DateTime.MinValue;

            var subCategories = await this.subCategoryRepository.GetActiveSubcategoriesAsync(category.CategoryId);

            DateTime mostRecentSubcategoryDate = subCategories
                .Select(sub => new[]
                {
                    allSubcategoriesLastModified.TryGetValue(sub.SubCategoryId, out var subMod) ? subMod : DateTime.MinValue,
                    allSubCategoriesItemsLastModified.TryGetValue(sub.SubCategoryId, out var itemMod) ? itemMod : DateTime.MinValue,
                    allSubCategoryAds.TryGetValue(sub.SubCategoryId, out var adMod) ? adMod : DateTime.MinValue
                }.Max())
                .DefaultIfEmpty(DateTime.MinValue)
                .Max();

            DateTime mostRecentCategoryAdDate = allCategoryAds.TryGetValue(category.CategoryId, out var catAdMod)
                ? catAdMod
                : DateTime.MinValue;

            // A category page lists its subcategories' listings, so it changed when any of them did.
            var lastChangeForCategoryOrSubcategory = OrFallback(
                new[]
                {
                    lastChangeToCategory,
                    mostRecentSubcategoryDate,
                    mostRecentCategoryAdDate,
                }.Max(),
                mostRecentUpdateDate);

            siteMapHelper.AddUrl(
                $"{domain}/{category.CategoryKey}",
                lastChangeForCategoryOrSubcategory,
                ChangeFrequency.Weekly,
                0.6);

            // Paginated category pages — MUST match CategoryController's page size (MediumPageSize)
            // or the sitemap emits phantom /{category}/page/N URLs beyond the real page count.
            if (categoryEntryCounts.TryGetValue(category.CategoryId, out int totalCount) && totalCount > 0)
            {
                int categoryPages = (int)Math.Ceiling((double)totalCount / IntegerConstants.MediumPageSize);
                for (int i = 2; i <= categoryPages; i++)
                {
                    siteMapHelper.AddUrl(
                        $"{domain}/{category.CategoryKey}/page/{i}",
                        lastChangeForCategoryOrSubcategory,
                        ChangeFrequency.Weekly,
                        0.4);
                }
            }

            foreach (var subCategory in subCategories)
            {
                this.AddSubcategoriesAsync(
                    mostRecentUpdateDate,
                    siteMapHelper,
                    allSubcategoriesLastModified,
                    allSubCategoriesItemsLastModified,
                    allSubCategoryAds,
                    subcategoryEntryCounts,
                    category,
                    lastChangeToCategory,
                    subCategory,
                    domain);
            }
        }

        private void AddSubcategoriesAsync(
            DateTime mostRecentUpdateDate,
            SiteMapHelper siteMapHelper,
            Dictionary<int, DateTime> allSubcategoriesLastModified,
            Dictionary<int, DateTime> allSubCategoriesItemsLastModified,
            Dictionary<int, DateTime> allSubCategoryAds,
            Dictionary<int, int> subcategoryEntryCounts,
            DirectoryManager.Data.Models.Category category,
            DateTime lastChangeToCategory,
            DirectoryManager.Data.Models.Subcategory subCategory,
            string domain)
        {
            int subCategoryId = subCategory.SubCategoryId;

            DateTime lastChangeToSubcategory = allSubcategoriesLastModified.TryGetValue(subCategoryId, out var subMod)
                ? subMod
                : lastChangeToCategory;

            DateTime lastChangeToSubcategoryItem = allSubCategoriesItemsLastModified.TryGetValue(subCategoryId, out var itemMod)
                ? itemMod
                : lastChangeToSubcategory;

            DateTime lastChangeToSubcategoryAd = allSubCategoryAds.TryGetValue(subCategoryId, out var adMod)
                ? adMod
                : lastChangeToSubcategoryItem;

            DateTime lastModified = OrFallback(
                new[]
                {
                    lastChangeToSubcategory,
                    lastChangeToSubcategoryItem,
                    lastChangeToSubcategoryAd,
                }.Max(),
                mostRecentUpdateDate);

            // Base subcategory page
            siteMapHelper.AddUrl(
                $"{domain}/{category.CategoryKey}/{subCategory.SubCategoryKey}",
                lastModified,
                ChangeFrequency.Weekly,
                0.5);

            // Paginated subcategory pages
            if (!subcategoryEntryCounts.TryGetValue(subCategoryId, out var entryCount))
            {
                return;
            }

            // MUST match SubcategoryController's page size (MediumPageSize) — see the category note above.
            int pageSize = IntegerConstants.MediumPageSize;
            int totalPages = (int)Math.Ceiling(entryCount / (double)pageSize);

            for (int i = 2; i <= totalPages; i++)
            {
                siteMapHelper.AddUrl(
                    $"{domain}/{category.CategoryKey}/{subCategory.SubCategoryKey}/page/{i}",
                    lastModified,
                    ChangeFrequency.Weekly,
                    0.3);
            }
        }

        // ==========================================================
        // NEWEST
        // ==========================================================
        // Every page of the list. Deeper /newest/page/N pages are a rolling window whose contents
        // shift with every new listing, so they are noindexed, but they are listed here because
        // the static mirror only carries pages that are in the sitemap, and the pagination links
        // on the main site must not lead to missing pages.
        private async Task AddNewestPagesAsync(DateTime date, SiteMapHelper siteMapHelper, string domain)
        {
            siteMapHelper.AddUrl($"{domain}/newest", date, ChangeFrequency.Daily, 0.4);

            int totalEntries = await this.directoryEntryRepository.TotalActive();
            int totalPages = PagingHelper.TotalPages(totalEntries, IntegerConstants.MaxPageSize);
            for (int page = 2; page <= totalPages; page++)
            {
                siteMapHelper.AddUrl($"{domain}/newest/page/{page}", date, ChangeFrequency.Daily, 0.1);
            }
        }

        // ==========================================================
        // STATIC PAGES
        // ==========================================================
        private async Task AddPagesAsync(DateTime date, DateTime listingsDate, DateTime siteWideDate, SiteMapHelper siteMapHelper)
        {
            var contactHtmlConfig = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.ContactHtml);

            if (contactHtmlConfig != null && !string.IsNullOrWhiteSpace(contactHtmlConfig.Content))
            {
                var contactHtmlLastModified = new[] { contactHtmlConfig?.UpdateDate, contactHtmlConfig?.CreateDate }
                    .Where(d => d.HasValue)
                    .Max() ?? date;

                siteMapHelper.AddUrl(
                    string.Format("{0}/contact", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                    contactHtmlLastModified,
                    ChangeFrequency.Monthly,
                    0.8);
            }

            var aboutHtmlConfig = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.AboutHtml);

            if (aboutHtmlConfig != null && !string.IsNullOrWhiteSpace(aboutHtmlConfig.Content))
            {
                var aboutHtmlLastModified = new[] { aboutHtmlConfig?.UpdateDate, aboutHtmlConfig?.CreateDate }
                    .Where(d => d.HasValue)
                    .Max() ?? date;

                siteMapHelper.AddUrl(
                    string.Format("{0}/about", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                    aboutHtmlLastModified,
                    ChangeFrequency.Monthly,
                    0.6);
            }

            siteMapHelper.AddUrl(
                string.Format("{0}/other-directories", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                date,
                ChangeFrequency.Monthly,
                0.3);

            var termsHtmlConfig = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.TermsAndConditionsHtml);

            if (termsHtmlConfig != null && !string.IsNullOrWhiteSpace(termsHtmlConfig.Content))
            {
                var termsHtmlLastModified = new[] { termsHtmlConfig?.UpdateDate, termsHtmlConfig?.CreateDate }
                    .Where(d => d.HasValue)
                    .Max() ?? date;

                siteMapHelper.AddUrl(
                    string.Format("{0}/terms", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                    termsHtmlLastModified,
                    ChangeFrequency.Monthly,
                    0.4);
            }

            var donationHtmlConfig = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.DonationHtml);

            if (donationHtmlConfig != null && !string.IsNullOrWhiteSpace(donationHtmlConfig.Content))
            {
                var donationHtmlLastModified = new[] { donationHtmlConfig?.UpdateDate, donationHtmlConfig?.CreateDate }
                    .Where(d => d != null)
                    .Max() ?? date;

                siteMapHelper.AddUrl(
                    string.Format("{0}/donate", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                    donationHtmlLastModified,
                    ChangeFrequency.Monthly,
                    0.2);
            }

            var categoryDates = (await this.categoryRepository.GetAllCategoriesLastChangeDatesAsync()).Values.DefaultIfEmpty(date).Max();
            var subcategoryDates = (await this.subCategoryRepository.GetAllSubCategoriesLastChangeDatesAsync()).Values.DefaultIfEmpty(date).Max();

            // The HTML sitemap lists categories and subcategories only.
            siteMapHelper.AddUrl(
                string.Format("{0}/sitemap", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                OrFallback(new[] { categoryDates, subcategoryDates }.Max(), date),
                ChangeFrequency.Weekly,
                0.3);

            var faqHtmlConfig = await this.contentSnippetRepository.GetAsync(SiteConfigSetting.FAQHtml);
            var faqLastModified = new[] { faqHtmlConfig?.UpdateDate, faqHtmlConfig?.CreateDate }
                .Where(d => d.HasValue)
                .Max() ?? date;

            siteMapHelper.AddUrl(
                string.Format("{0}/faq", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                faqLastModified,
                ChangeFrequency.Weekly,
                0.3);

            // Every paid sponsor on one page (static, so the mirror picks it up). Sponsor changes of
            // every type (bought, edited, started, ended) are part of the site-wide date; category
            // and subcategory dates count for renames.
            var spotsLastModified = new[]
            {
                siteWideDate,
                categoryDates,
                subcategoryDates,
            }.Max();

            siteMapHelper.AddUrl(
                string.Format("{0}/{1}", WebRequestHelper.GetCurrentDomain(this.HttpContext), SponsorsAndFeaturedController.PagePath),
                spotsLastModified,
                ChangeFrequency.Daily,
                0.4);

            siteMapHelper.AddUrl(
                string.Format("{0}/network", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                date,
                ChangeFrequency.Monthly,
                0.4);


            siteMapHelper.AddUrl(
                string.Format("{0}/rss/feed.xml", WebRequestHelper.GetCurrentDomain(this.HttpContext)),
                listingsDate,
                ChangeFrequency.Daily,
                0.9);
        }

        // ==========================================================
        // COUNTRIES (MINIMAL: uses precomputed counts)
        // ==========================================================
        private void AddCountriesToSitemap(
            SiteMapHelper siteMapHelper,
            string domain,
            IReadOnlyList<DirectoryManager.Data.Models.TransferModels.CountryCountRow> countryCounts,
            DateTime siteWideLastMod)
        {
            var countriesMap = CountryHelper.GetCountries(); // ISO2 -> Full Name

            var byCountry = (countryCounts ?? Array.Empty<DirectoryManager.Data.Models.TransferModels.CountryCountRow>())
                .Select(x => new
                {
                    Code = (x.CountryCode ?? string.Empty).Trim().ToUpperInvariant(),
                    x.Count
                })
                .Where(x => x.Count > 0 && countriesMap.ContainsKey(x.Code))
                .Select(x =>
                {
                    string name = CountryHelper.GetCountryName(x.Code);
                    string slug = StringHelpers.UrlKey(name);
                    return new { x.Code, Name = name, Slug = slug, x.Count };
                })
                .OrderBy(x => x.Name)
                .ToList();

            if (byCountry.Count == 0)
            {
                return;
            }

            // /countries index + pagination
            int countriesPageSize = IntegerConstants.MaxPageSize;
            int countriesTotal = byCountry.Count;
            int countriesPages = (int)Math.Ceiling(countriesTotal / (double)countriesPageSize);

            for (int page = 1; page <= countriesPages; page++)
            {
                string url = page == 1
                    ? $"{domain}/countries"
                    : $"{domain}/countries/page/{page}";

                siteMapHelper.AddUrl(
                    url,
                    siteWideLastMod,
                    ChangeFrequency.Monthly,
                    page == 1 ? 0.3 : 0.2);
            }

            // /countries/{slug} + pagination — MUST match CountriesController's page size (MaxPageSize)
            // or the sitemap lists phantom /countries/{slug}/page/N beyond the real page count.
            int countryEntriesPageSize = IntegerConstants.MaxPageSize;

            foreach (var c in byCountry)
            {
                int pages = (int)Math.Ceiling(c.Count / (double)countryEntriesPageSize);

                siteMapHelper.AddUrl(
                    $"{domain}/countries/{c.Slug}",
                    siteWideLastMod,
                    ChangeFrequency.Weekly,
                    0.5);

                for (int i = 2; i <= pages; i++)
                {
                    siteMapHelper.AddUrl(
                        $"{domain}/countries/{c.Slug}/page/{i}",
                        siteWideLastMod,
                        ChangeFrequency.Weekly,
                        0.3);
                }
            }
        }

        // ==========================================================
        // UTILS
        // ==========================================================

        private static DateTime DeployedAtUtc()
        {
            try
            {
                var location = typeof(SiteMapController).Assembly.Location;
                if (string.IsNullOrEmpty(location) || !System.IO.File.Exists(location))
                {
                    return DateTime.MinValue;
                }

                var t = System.IO.File.GetLastWriteTimeUtc(location);

                // Whole seconds, so the value is stable between requests.
                return new DateTime(t.Ticks - (t.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
            }
            catch (IOException)
            {
                return DateTime.MinValue;
            }
            catch (UnauthorizedAccessException)
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>A real date, or <paramref name="fallback"/> when the source had none.</summary>
        private static DateTime OrFallback(DateTime value, DateTime fallback) =>
            value <= DateTime.MinValue.AddDays(1) ? fallback : value;

        private DateTime GetLatestUpdateDate(
            DateTime? lastDirectoryEntryDate,
            DateTime? lastContentSnippetUpdate,
            DateTime? lastPaidInvoiceUpdate,
            DateTime? nextAdExpiration,
            DateTime? lastSponsorExpiration)
        {
            var now = DateTime.UtcNow;
            var candidates = new List<DateTime>();

            void AddIfPast(DateTime? dt)
            {
                if (dt.HasValue && dt.Value <= now)
                {
                    candidates.Add(dt.Value);
                }
            }

            AddIfPast(lastDirectoryEntryDate);
            AddIfPast(lastContentSnippetUpdate);
            AddIfPast(lastPaidInvoiceUpdate);
            AddIfPast(nextAdExpiration);
            AddIfPast(lastSponsorExpiration);

            return candidates.Count > 0 ? candidates.Max() : DateTime.MinValue;
        }
    }
}
