using DirectoryManager.Web.Extensions;
using System.Globalization;
using System.Text;
using DirectoryManager.Common.Helpers;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.DisplayFormatting.Models;
using DirectoryManager.Web.Charting;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Forecasting;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Models.Reports;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace DirectoryManager.Web.Controllers
{
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    public class SponsoredListingInvoiceController : Controller
    {
        private readonly ISponsoredListingInvoiceRepository invoiceRepository;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly ICategoryRepository categoryRepository;
        private readonly ISubcategoryRepository subCategoryRepository;
        private readonly ICacheService cacheService;
        private readonly IChurnService churnService;
        private readonly ISponsoredListingActivator activator;
        private readonly BtcPayServer.API.Interfaces.IBtcPayServerService btcPay;
        private readonly DirectoryManager.Web.Services.Pricing.XmrPriceHistoryClient xmrPrices;
        private readonly ILogger<SponsoredListingInvoiceController> logger;

        public SponsoredListingInvoiceController(
            ISponsoredListingInvoiceRepository invoiceRepository,
            IDirectoryEntryRepository directoryEntryRepository,
            ICategoryRepository categoryRepository,
            ISubcategoryRepository subCategoryRepository,
            ICacheService cacheService,
            IChurnService churnService,
            ISponsoredListingActivator activator,
            BtcPayServer.API.Interfaces.IBtcPayServerService btcPay,
            DirectoryManager.Web.Services.Pricing.XmrPriceHistoryClient xmrPrices,
            ILogger<SponsoredListingInvoiceController> logger)
        {
            this.invoiceRepository = invoiceRepository;
            this.directoryEntryRepository = directoryEntryRepository;
            this.categoryRepository = categoryRepository;
            this.subCategoryRepository = subCategoryRepository;
            this.cacheService = cacheService;
            this.churnService = churnService ?? throw new ArgumentNullException(nameof(churnService));
            this.activator = activator;
            this.btcPay = btcPay;
            this.xmrPrices = xmrPrices;
            this.logger = logger;
        }

        [Route("sponsoredlistinginvoice")]
        [HttpGet]
        public async Task<IActionResult> Index(
            int page = 1,
            int pageSize = IntegerConstants.DefaultPageSize)
        {
            var (invoices, totalItems) = await this.invoiceRepository
                                               .GetPageAsync(page, pageSize)
                                               .ConfigureAwait(false);

            var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

            this.ViewBag.CurrentPage = page;
            this.ViewBag.PageSize = pageSize;
            this.ViewBag.TotalItems = totalItems;
            this.ViewBag.TotalPages = totalPages;
            this.ViewBag.IsPaidOnly = false;
            this.ViewBag.CurrentUsdPerXmr = await this.GetCurrentUsdPerXmrAsync().ConfigureAwait(false);

            return this.View(invoices);
        }

        [Route("sponsoredlistinginvoice/paid")]
        [HttpGet]
        public async Task<IActionResult> PaidIndex(int page = 1, int pageSize = IntegerConstants.DefaultPageSize)
        {
            var (invoices, totalItems) = await this.invoiceRepository
                                               .GetPageByTypeAsync(page, pageSize, PaymentStatus.Paid)
                                               .ConfigureAwait(false);

            var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

            this.ViewBag.CurrentPage = page;
            this.ViewBag.PageSize = pageSize;
            this.ViewBag.TotalItems = totalItems;
            this.ViewBag.TotalPages = totalPages;
            this.ViewBag.IsPaidOnly = true;
            this.ViewBag.CurrentUsdPerXmr = await this.GetCurrentUsdPerXmrAsync().ConfigureAwait(false);

            return this.View("Index", invoices);
        }

        [Route("sponsoredlistinginvoice/details")]
        [HttpGet]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return this.NotFound();
            }

            var invoice = await this.invoiceRepository
                                   .GetByIdAsync(id.Value)
                                   .ConfigureAwait(false);
            if (invoice == null)
            {
                return this.NotFound();
            }

            var link2Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link2Name);
            var link3Name = await this.cacheService.GetSnippetAsync(SiteConfigSetting.Link3Name);

            var entry = await this.directoryEntryRepository
                                   .GetByIdAsync(invoice.DirectoryEntryId)
                                   .ConfigureAwait(false);
            if (entry == null)
            {
                return this.NotFound();
            }

            if (invoice.SponsorshipType == SponsorshipType.SubcategorySponsor
                && invoice.SubCategoryId.HasValue)
            {
                var subcategory = (await this.subCategoryRepository
                                             .GetAllActiveSubCategoriesAsync()
                                             .ConfigureAwait(false))
                                  .OrderBy(sc => sc.Category.Name)
                                  .ThenBy(sc => sc.Name)
                                  .FirstOrDefault(sc => sc.SubCategoryId == invoice.SubCategoryId.Value);
                this.ViewBag.Subcategory = subcategory;
            }
            else if (invoice.SponsorshipType == SponsorshipType.CategorySponsor
                     && invoice.CategoryId.HasValue)
            {
                var category = await this.categoryRepository
                                           .GetByIdAsync(invoice.CategoryId.Value)
                                           .ConfigureAwait(false);
                this.ViewBag.Category = category;
            }

            // Current rate from BTCPay, so the page can show what the coins received are worth now.
            var rateNow = await this.GetCurrentUsdPerXmrAsync().ConfigureAwait(false);
            this.ViewBag.CurrentUsdPerXmr = rateNow;

            // Sell-or-hold reading for the coins this payment brought in, from the past year of daily prices.
            if (invoice.PaymentStatus == PaymentStatus.Paid && invoice.PaidInCurrency == Currency.XMR && rateNow.HasValue)
            {
                var today = DateTime.UtcNow.Date;
                var history = await this.GetDailyCoinPricesAsync(
                    today.AddDays(-(DirectoryManager.Web.Revenue.SellHoldAdvice.HistoryDays + 1)), today).ConfigureAwait(false);
                this.ViewBag.SellHold = DirectoryManager.Web.Revenue.SellHoldAdvice.Build(rateNow, invoice.PaymentRate, history, today);
            }

            this.ViewBag.SelectedDirectoryEntry = new DirectoryEntryViewModel
            {
                CreateDate = entry.CreateDate,
                UpdateDate = entry.UpdateDate,
                DateOption = DisplayFormatting.Enums.DateDisplayOption.NotDisplayed,
                IsSponsored = false,
                Link2Name = link2Name,
                Link3Name = link3Name,
                Link = entry.Link,
                Name = entry.Name,
                DirectoryEntryKey = entry.DirectoryEntryKey,
                Description = entry.Description,
                DirectoryEntryId = entry.DirectoryEntryId,
                DirectoryStatus = entry.DirectoryStatus,
                Link2 = entry.Link2,
                Link3 = entry.Link3,
                StreetAddress = entry.StreetAddress,
                City = entry.City,
                StateRegion = entry.StateRegion,
                PostalCode = entry.PostalCode,
                Note = entry.Note,
                Processor = entry.Processor,
                SubCategoryId = entry.SubCategoryId,
                CountryCode = entry.CountryCode,
                PgpKey = entry.PgpKey
            };

            return this.View(invoice);
        }

        [Route("sponsoredlistinginvoice/edit/{id:int}")]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var invoice = await this.invoiceRepository.GetByIdAsync(id).ConfigureAwait(false);
            if (invoice == null)
            {
                return this.NotFound();
            }

            this.ViewBag.PaymentStatusOptions = BuildPaymentStatusOptions(invoice.PaymentStatus);
            return this.View(invoice);
        }

        [Route("sponsoredlistinginvoice/edit/{id:int}")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, PaymentStatus paymentStatus, string? email)
        {
            var invoice = await this.invoiceRepository.GetByIdAsync(id).ConfigureAwait(false);
            if (invoice == null)
            {
                return this.NotFound();
            }

            var oldStatus = invoice.PaymentStatus;
            var oldEmail = invoice.Email;

            invoice.PaymentStatus = paymentStatus;
            invoice.Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();

            var ok = true;
            try
            {
                // Marking an invoice paid also creates (or extends) the sponsored listing it paid
                // for, so a payment the webhook missed can be activated from here.
                await this.activator.SaveAndActivateAsync(invoice).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.logger.LogError(ex, "Admin edit of invoice {InvoiceId} failed to save or activate.", invoice.InvoiceId);
                ok = false;
            }

            if (!ok)
            {
                this.ModelState.AddModelError(string.Empty, "Failed to update the invoice, or to create the sponsored listing it paid for. Check the logs.");
                this.ViewBag.PaymentStatusOptions = BuildPaymentStatusOptions(invoice.PaymentStatus);
                return this.View(invoice);
            }

            var admin = this.User?.Identity?.Name ?? "(unknown)";
            if (oldStatus != paymentStatus)
            {
                this.logger.LogInformation(
                    "Invoice {InvoiceId} (id {Id}) PaymentStatus changed by {Admin}: {Old} -> {New}",
                    invoice.InvoiceId, invoice.SponsoredListingInvoiceId, admin, oldStatus, paymentStatus);
            }

            if (!string.Equals(oldEmail ?? string.Empty, invoice.Email ?? string.Empty, StringComparison.Ordinal))
            {
                this.logger.LogInformation(
                    "Invoice {InvoiceId} (id {Id}) Email changed by {Admin}.",
                    invoice.InvoiceId, invoice.SponsoredListingInvoiceId, admin);
            }

            return this.RedirectToAction(nameof(this.Details), new { id });
        }

        /// <summary>
        /// Admin page relating each paid invoice to the XMR price: when customers paid against the
        /// price, how many coins came in, discounts, and what the coins are worth now.
        /// </summary>
        [HttpGet("sponsoredlistinginvoice/price-timing")]
        public async Task<IActionResult> PriceTiming(DateTime? startDate, DateTime? endDate)
        {
            var (start, end) = await this.ResolvePriceTimingWindowAsync(startDate, endDate).ConfigureAwait(false);
            var (data, pricesLoaded) = await this.BuildPriceTimingAsync(start, end).ConfigureAwait(false);

            return this.View(new DirectoryManager.Web.Models.Reports.PriceTimingViewModel
            {
                StartDate = start,
                EndDate = end,
                Data = data,
                PriceHistoryLoaded = pricesLoaded,
            });
        }

        [HttpGet("sponsoredlistinginvoice/price-timing/chart")]
        public async Task<IActionResult> PriceTimingChart(DateTime? startDate, DateTime? endDate, string? kind)
        {
            var (start, end) = await this.ResolvePriceTimingWindowAsync(startDate, endDate).ConfigureAwait(false);
            var (data, _) = await this.BuildPriceTimingAsync(start, end).ConfigureAwait(false);

            var png = string.Equals(kind, "amounts", StringComparison.OrdinalIgnoreCase)
                ? DirectoryManager.Web.Charting.PriceTimingPlotting.PaymentAmounts(data, start, end)
                : DirectoryManager.Web.Charting.PriceTimingPlotting.PriceWithPayments(data, "XMR", start, end);

            return this.File(png, StringConstants.PngImage);
        }

        // With no start date given: the last year, or from 30 days before the first paid invoice when
        // payments began more recently than that (so a young site's chart isn't mostly empty).
        private async Task<(DateTime Start, DateTime End)> ResolvePriceTimingWindowAsync(DateTime? startDate, DateTime? endDate)
        {
            if (!startDate.HasValue)
            {
                var invoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
                var paid = invoices.Where(i => i.PaymentStatus == PaymentStatus.Paid).ToList();
                if (paid.Count > 0)
                {
                    var firstMinus30 = paid.Min(i => i.CreateDate).Date.AddDays(-30);
                    var yearAgo = DateTime.UtcNow.AddYears(-1).Date;
                    startDate = firstMinus30 > yearAgo ? firstMinus30 : yearAgo;
                }
            }

            return PriceTimingWindow(startDate, endDate);
        }

        private static (DateTime Start, DateTime End) PriceTimingWindow(DateTime? startDate, DateTime? endDate)
        {
            var now = DateTime.UtcNow;
            var from = startDate?.Date ?? now.AddYears(-1).Date;
            var to = endDate?.Date ?? now.Date;
            if (to < from)
            {
                (from, to) = (to, from);
            }

            // Keep the window sane: nothing before 2015 or after today, so a typed-in date can
            // neither underflow the lookback nor ask the price source for decades of data.
            var earliest = new DateTime(2015, 1, 1);
            from = from < earliest ? earliest : (from > now.Date ? now.Date : from);
            to = to > now.Date ? now.Date : (to < from ? from : to);

            return (
                new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc));
        }

        private async Task<(DirectoryManager.Web.Revenue.PriceTimingResult Data, bool PricesLoaded)> BuildPriceTimingAsync(DateTime start, DateTime end)
        {
            var invoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
            var prices = await this.GetDailyCoinPricesAsync(
                start.Date.AddDays(-(DirectoryManager.Web.Revenue.PriceTimingReport.LookbackDays + 1)), end.Date).ConfigureAwait(false);
            var rateNow = await this.GetCurrentUsdPerXmrAsync().ConfigureAwait(false);

            var data = DirectoryManager.Web.Revenue.PriceTimingReport.Build(invoices, prices, rateNow, start, end, Currency.XMR);
            return (data, prices.Count > 0);
        }

        // Daily USD price per UTC day. Kept for ten minutes so the page and its two chart images share one lookup.
        private async Task<IReadOnlyDictionary<DateTime, decimal>> GetDailyCoinPricesAsync(DateTime fromDay, DateTime toDay)
        {
            var cache = this.HttpContext.RequestServices.GetService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            var key = $"price-timing-daily:{fromDay:yyyyMMdd}:{toDay:yyyyMMdd}";
            if (cache != null && cache.TryGetValue(key, out var cached) && cached is Dictionary<DateTime, decimal> hit)
            {
                return hit;
            }

            Dictionary<DateTime, decimal> prices;
            try
            {
                prices = await this.xmrPrices.GetDailyAsync(fromDay, toDay).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this.logger.LogWarning(ex, "Daily XMR price history could not be loaded");
                prices = new Dictionary<DateTime, decimal>();
            }

            if (cache != null && prices.Count > 0)
            {
                Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(cache, key, prices, TimeSpan.FromMinutes(10));
            }

            return prices;
        }

        /// <summary>
        /// The current XMR/USD rate from our BTCPay store (the same rate source new invoices lock from).
        /// Null when BTCPay can't be reached, so the pages still load without the "value now" figures.
        /// </summary>
        private async Task<decimal?> GetCurrentUsdPerXmrAsync()
        {
            try
            {
                var rate = await this.btcPay.GetXmrRateAsync("USD").ConfigureAwait(false);
                return rate > 0m ? rate : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this.logger.LogWarning(ex, "Current XMR/USD rate from BTCPay could not be loaded");
                return null;
            }
        }

        private static List<SelectListItem> BuildPaymentStatusOptions(PaymentStatus current) =>
            Enum.GetValues(typeof(PaymentStatus))
                .Cast<PaymentStatus>()
                .Select(s => new SelectListItem
                {
                    Value = ((int)s).ToString(CultureInfo.InvariantCulture),
                    Text = s.ToString(),
                    Selected = s == current,
                })
                .ToList();

        [Route("report")]
        [Route("sponsoredlistinginvoice/report")]
        [HttpGet]
        public async Task<IActionResult> Report(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var fromDate = startDate?.Date ?? now.AddYears(-defaultYears).Date;
            var toDate = endDate?.Date ?? now.Date;

            var model = new InvoiceQueryViewModel
            {
                StartDate = new DateTime(fromDate.Year, fromDate.Month, fromDate.Day, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(toDate.Year, toDate.Month, toDate.Day, 23, 59, 59, DateTimeKind.Utc),
                SponsorshipType = sponsorshipType,
                DisplayCurrency = displayCurrency ?? Currency.USD,
                SubCategoryId = subCategoryId
            };

            // Sponsorship type dropdown
            model.SponsorshipTypeOptions = Enum.GetValues(typeof(SponsorshipType))
                .Cast<SponsorshipType>()
                .Where(st => st != SponsorshipType.Unknown)
                .Select(st => new SelectListItem
                {
                    Value = st.ToString(),
                    Text = st.ToString(),
                    Selected = sponsorshipType.HasValue && sponsorshipType.Value == st
                })
                .Prepend(new SelectListItem { Value = "", Text = "All", Selected = !sponsorshipType.HasValue })
                .ToList();

            // Currency dropdown
            model.DisplayCurrencyOptions = Enum.GetValues(typeof(Currency))
                .Cast<Currency>()
                .Where(c => c != Currency.Unknown && c != Currency.UsdtEth && c != Currency.ETH)
                .Select(c => new SelectListItem
                {
                    Value = c.ToString(),
                    Text = c.ToString(),
                    Selected = c == model.DisplayCurrency
                })
                .ToList();

            // Subcategory dropdown
            var subs = await this.subCategoryRepository.GetAllActiveSubCategoriesAsync().ConfigureAwait(false);
            model.SubCategoryOptions = subs
                .OrderBy(s => s.Category.Name).ThenBy(s => s.Name)
                .Select(s => new SelectListItem
                {
                    Value = s.SubCategoryId.ToString(),
                    Text = CategoryFormatter.Format(s.Category.Name, s.Name),
                    Selected = subCategoryId.HasValue && s.SubCategoryId == subCategoryId.Value
                })
                .Prepend(new SelectListItem { Value = "", Text = "All Subcategories", Selected = !subCategoryId.HasValue })
                .ToList();

            // Fetch and filter paid invoices in date window
            var allInvoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
            var filtered = allInvoices.Where(inv =>
                inv.CreateDate >= model.StartDate &&
                inv.CreateDate <= model.EndDate &&
                inv.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                filtered = filtered.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                filtered = filtered.Where(inv => inv.SubCategoryId == subCategoryId.Value);
            }

            // Total in selected currency (generic)
            model.TotalInDisplayCurrency = filtered.Sum(inv => inv.AmountIn(model.DisplayCurrency));

            // Keep legacy fields if needed elsewhere
            model.TotalPaidAmount = filtered.Sum(inv => inv.PaidAmount);
            model.TotalAmount = filtered.Sum(inv => inv.Amount);
            model.PaidInCurrency = filtered.Select(inv => inv.PaidInCurrency).FirstOrDefault();
            model.Currency = filtered.Select(inv => inv.Currency).FirstOrDefault();

            // --- FX lines ---
            if (model.DisplayCurrency == Currency.USD)
            {
                var avgUsdPerXmr = AverageUsdPerUnit(filtered, Currency.XMR);

                if (avgUsdPerXmr.HasValue)
                {
                    model.AverageUsdPerXmr = avgUsdPerXmr.Value;
                    model.ImpliedTotalInXmrAtAvg = model.TotalInDisplayCurrency / model.AverageUsdPerXmr;
                }
                else
                {
                    model.AverageUsdPerXmr = null;
                    model.ImpliedTotalInXmrAtAvg = null;
                }

                model.AverageUsdPerUnitForDisplayCurrency = null; // not shown in USD mode
            }
            else
            {
                model.AverageUsdPerUnitForDisplayCurrency = AverageUsdPerUnit(filtered, model.DisplayCurrency);

                model.AverageUsdPerXmr = null;
                model.ImpliedTotalInXmrAtAvg = null;
            }

            // ----- Prepaid FUTURE services (apply same higher-level filters) -----
            var asOfUtc = DateTime.UtcNow.Date;
            var futurePaid = allInvoices.Where(inv => inv.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                futurePaid = futurePaid.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                futurePaid = futurePaid.Where(inv => inv.SubCategoryId == subCategoryId.Value);
            }

            decimal futureRevenue = 0m;
            DateTime? paidThrough = null;
            var intervals = new List<(DateTime S, DateTime E)>();

            foreach (var inv in futurePaid)
            {
                // CampaignEndDate is EXCLUSIVE (start + offer.Days), so a 30-day campaign covers
                // the 30 days [start, end) — not 31. Its last served day is end - 1.
                var start = inv.CampaignStartDate.Date;
                var endExclusive = inv.CampaignEndDate.Date;
                if (endExclusive <= start)
                {
                    continue;
                }

                var os = start < asOfUtc ? asOfUtc : start;
                var lastServedDay = endExclusive.AddDays(-1);
                if (lastServedDay < os)
                {
                    continue;
                }

                intervals.Add((os, lastServedDay));

                futureRevenue += ProratedFutureAmount(
                    inv.AmountIn(model.DisplayCurrency), start, endExclusive, asOfUtc);

                if (!paidThrough.HasValue || lastServedDay > paidThrough.Value)
                {
                    paidThrough = lastServedDay;
                }
            }

            static int CountDistinctDays(List<(DateTime S, DateTime E)> ivals)
            {
                if (ivals.Count == 0)
                {
                    return 0;
                }

                ivals.Sort((a, b) => a.S.CompareTo(b.S));
                var curS = ivals[0].S;
                var curE = ivals[0].E;
                long total = 0;
                for (int i = 1; i < ivals.Count; i++)
                {
                    var (s, e) = ivals[i];
                    if (s <= curE.AddDays(1))
                    {
                        if (e > curE)
                        {
                            curE = e;
                        }
                    }
                    else
                    {
                        total += InclusiveDays(curS, curE);
                        curS = s;
                        curE = e;
                    }
                }

                total += InclusiveDays(curS, curE);
                return (int)total;
            }

            model.FutureRevenueInDisplayCurrency = futureRevenue;
            model.PaidThroughDateUtc = paidThrough;
            model.FutureServiceDaysDistinct = CountDistinctDays(intervals);
            model.FutureServiceDaysContinuous =
                paidThrough.HasValue && paidThrough.Value >= asOfUtc
                    ? InclusiveDays(asOfUtc, paidThrough.Value)
                    : 0;

            // ----- Income by advertiser country code (same window + filters) -----
            var countryGroups = filtered
                .GroupBy(inv => NormalizeCountryCode(inv.DirectoryEntry?.CountryCode))
                .Select(g => new
                {
                    CountryCode = g.Key,
                    Total = g.Sum(inv => inv.AmountIn(model.DisplayCurrency)),
                    Count = g.Count()
                })
                .Where(x => x.Total > 0m)
                .OrderByDescending(x => x.Total)
                .ToList();

            var countryGrand = countryGroups.Sum(x => x.Total);

            model.CountryRevenueRows = countryGroups
                .Select(x => new DirectoryManager.Web.Models.Reports.CountryRevenueRow
                {
                    CountryCode = x.CountryCode,
                    CountryName = CountryDisplayName(x.CountryCode),
                    Total = x.Total,
                    InvoiceCount = x.Count,
                    Percent = countryGrand > 0m ? (double)(x.Total / countryGrand) * 100.0 : 0.0
                })
                .ToList();

            // ----- Per-payment value: USD when paid vs. the XMR received at today's price -----
            model.CurrentUsdPerXmr = await this.GetCurrentUsdPerXmrAsync().ConfigureAwait(false);
            model.PaymentRows = filtered
                .OrderByDescending(inv => inv.CreateDate)
                .Select(inv => DirectoryManager.Web.Models.Reports.PaymentValueRow.From(inv, model.CurrentUsdPerXmr))
                .ToList();

            return this.View(model);
        }

        [HttpGet("sponsoredlistinginvoice/monthlyavg-perlisting-dailyprice")]
        public async Task<IActionResult> MonthlyAvgPerListingDailyPriceChart(
            DateTime startDate,
            DateTime endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;

            // Normalize to first-of-month bounds for the UI range
            var monthStart = new DateTime(startDate.Year, startDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEndUI = new DateTime(endDate.Year, endDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var invoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);

            // Only PAID invoices
            var paid = invoices.Where(i => i.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                paid = paid.Where(i => i.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                paid = paid.Where(i => i.SubCategoryId == subCategoryId.Value);
            }

            var list = paid.ToList();
            if (!list.Any())
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            // Extend the plotted range to include the last paid-through month (so you see the full horizon)
            var paidThrough = list.Max(i => i.CampaignEndDate.Date);
            var paidThroughMonth = new DateTime(paidThrough.Year, paidThrough.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEnd = paidThroughMonth > monthEndUI ? paidThroughMonth : monthEndUI;

            var filterLabel = await this.BuildFilterLabelAsync(sponsorshipType, subCategoryId);

            var bytes = new InvoicePlotting()
                .CreateMonthlyAvgPerListingDailyPriceChart(list, currency, monthStart, monthEnd, filterLabel);

            return this.File(bytes, StringConstants.PngImage);
        }

        // ===================== Pricing Trends (daily avg paid price per slot, per type) =====================
        [Route("sponsoredlistinginvoice/pricing-trends")]
        [HttpGet]
        public async Task<IActionResult> PricingTrends(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var now = DateTime.UtcNow;
            var fromDate = startDate?.Date ?? now.AddYears(-1).Date;
            var toDate = endDate?.Date ?? now.Date;

            var model = new PricingTrendsViewModel
            {
                StartDate = new DateTime(fromDate.Year, fromDate.Month, fromDate.Day, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(toDate.Year, toDate.Month, toDate.Day, 23, 59, 59, DateTimeKind.Utc),
                SponsorshipType = sponsorshipType,
                DisplayCurrency = displayCurrency ?? Currency.USD,
                SubCategoryId = subCategoryId,
            };

            // Placement-type dropdown ("All (compare)" + the three real types).
            model.SponsorshipTypeOptions = PricingTrendCalculator.Types
                .Select(st => new SelectListItem
                {
                    Value = st.ToString(),
                    Text = FriendlySponsorship(st),
                    Selected = sponsorshipType.HasValue && sponsorshipType.Value == st,
                })
                .Prepend(new SelectListItem { Value = string.Empty, Text = "All (compare)", Selected = !sponsorshipType.HasValue })
                .ToList();

            // Currency dropdown.
            model.DisplayCurrencyOptions = Enum.GetValues(typeof(Currency))
                .Cast<Currency>()
                .Where(c => c != Currency.Unknown && c != Currency.UsdtEth && c != Currency.ETH)
                .Select(c => new SelectListItem
                {
                    Value = c.ToString(),
                    Text = c.ToString(),
                    Selected = c == model.DisplayCurrency,
                })
                .ToList();

            // Paid invoices are the whole basis of this report (who actually paid).
            var allInvoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
            var paid = allInvoices.Where(i => i.PaymentStatus == PaymentStatus.Paid).ToList();

            // Subcategory dropdown: ONLY subcategories with a paid campaign that OVERLAPS the chosen
            // date range. Because categories get re-organized over time, an all-time list would show
            // subcategories that don't belong to this window (stale / re-mapped); scoping to the
            // range keeps the options in sync with what the chart can actually plot.
            var rStart = model.StartDate.Date;
            var rEnd = model.EndDate.Date;

            bool OverlapsRange(SponsoredListingInvoice i) =>
                i.CampaignStartDate.Date <= rEnd && i.CampaignEndDate.Date >= rStart;

            var paidSubIds = paid
                .Where(i => i.SubCategoryId.HasValue && OverlapsRange(i))
                .Select(i => i.SubCategoryId!.Value)
                .Distinct()
                .ToHashSet();

            // Drop a stale selection: if the picked subcategory has no paid campaign in this range
            // (e.g. it was re-categorized), fall back to "all" so the dropdown and results agree.
            if (subCategoryId.HasValue && !paidSubIds.Contains(subCategoryId.Value))
            {
                subCategoryId = null;
                model.SubCategoryId = null;
            }

            var allSubs = await this.subCategoryRepository.GetAllAsync().ConfigureAwait(false);
            var catNames = (await this.categoryRepository.GetAllAsync().ConfigureAwait(false))
                .ToDictionary(c => c.CategoryId, c => c.Name);

            var payingSubs = allSubs
                .Where(s => paidSubIds.Contains(s.SubCategoryId))
                .Select(s => new
                {
                    s.SubCategoryId,
                    Label = CategoryFormatter.Format(
                        s.Category?.Name ?? (catNames.TryGetValue(s.CategoryId, out var cn) ? cn : "Unknown"),
                        s.Name),
                })
                .OrderBy(s => s.Label)
                .ToList();

            model.PayingSubcategoryCount = payingSubs.Count;
            model.SubCategoryOptions = payingSubs
                .Select(s => new SelectListItem
                {
                    Value = s.SubCategoryId.ToString(),
                    Text = s.Label,
                    Selected = subCategoryId.HasValue && s.SubCategoryId == subCategoryId.Value,
                })
                .Prepend(new SelectListItem { Value = string.Empty, Text = "All paying subcategories", Selected = !subCategoryId.HasValue })
                .ToList();

            if (subCategoryId.HasValue)
            {
                model.SubCategoryLabel = payingSubs.FirstOrDefault(s => s.SubCategoryId == subCategoryId.Value)?.Label;
            }

            // Restrict to the selected subcategory (if any) — the report is campaign-active driven,
            // so we do NOT filter by CreateDate; the calculator clamps to the range's days.
            var forCalc = subCategoryId.HasValue
                ? paid.Where(i => i.SubCategoryId == subCategoryId.Value)
                : paid;

            var data = PricingTrendCalculator.Build(forCalc, model.DisplayCurrency, model.StartDate, model.EndDate);

            var typesForSummary = sponsorshipType.HasValue
                ? new[] { sponsorshipType.Value }
                : PricingTrendCalculator.Types;

            model.Summary = typesForSummary
                .Select(t =>
                {
                    var st = data.Stats.TryGetValue(t, out var s) ? s : new PricingTrendStat();
                    return new PricingTrendSummaryRow
                    {
                        Type = t,
                        TypeLabel = FriendlySponsorship(t),
                        AvgPerDay = st.AvgPerDay,
                        MinPerDay = st.MinPerDay,
                        MaxPerDay = st.MaxPerDay,
                        DaysWithData = st.DaysWithData,
                        PaidInvoices = st.PaidInvoices,
                        ActiveListingDays = st.ActiveListingDays,
                    };
                })
                .ToList();

            // Suggested market price per placement type (median-based, recency-weighted) from paid history.
            model.MarketPrices = typesForSummary
                .Select(t =>
                {
                    var est = MarketPriceEstimator.Estimate(
                        forCalc, t, model.DisplayCurrency, model.StartDate, model.EndDate, model.RecentWindowDays);
                    return new MarketPriceRow
                    {
                        Type = t,
                        TypeLabel = FriendlySponsorship(t),
                        HasData = est.HasData,
                        SuggestedPerDay = est.SuggestedPerDay,
                        SuggestedPerCampaign = est.SuggestedPerCampaign,
                        MedianPerDay = est.MedianPerDay,
                        P25PerDay = est.P25PerDay,
                        P75PerDay = est.P75PerDay,
                        HasRecent = est.HasRecent,
                        RecentPerDay = est.RecentPerDay,
                        TrendPercent = est.TrendPercent,
                        TypicalCampaignDays = est.TypicalCampaignDays,
                        PaidInvoices = est.PaidInvoices,
                        ActiveListingDays = est.ActiveListingDays,
                    };
                })
                .ToList();

            return this.View(model);
        }

        [HttpGet("sponsoredlistinginvoice/pricing-trends-chart")]
        public async Task<IActionResult> PricingTrendsChart(
            DateTime startDate,
            DateTime endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;

            var allInvoices = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
            IEnumerable<SponsoredListingInvoice> paid = allInvoices.Where(i => i.PaymentStatus == PaymentStatus.Paid);

            if (subCategoryId.HasValue)
            {
                paid = paid.Where(i => i.SubCategoryId == subCategoryId.Value);
            }

            var filterLabel = await this.BuildPricingFilterLabelAsync(sponsorshipType, subCategoryId).ConfigureAwait(false);

            var bytes = new InvoicePlotting()
                .CreateDailyAvgPriceByTypeChart(paid.ToList(), currency, startDate, endDate, sponsorshipType, filterLabel);

            if (bytes == null || bytes.Length == 0)
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No paid data in range</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            return this.File(bytes, StringConstants.PngImage);
        }

        private async Task<string> BuildPricingFilterLabelAsync(SponsorshipType? sponsorshipType, int? subCategoryId)
        {
            string left = sponsorshipType.HasValue ? FriendlySponsorship(sponsorshipType) : "All placements";

            if (!subCategoryId.HasValue)
            {
                return left;
            }

            var sub = await this.subCategoryRepository.GetByIdAsync(subCategoryId.Value).ConfigureAwait(false);
            if (sub is null)
            {
                return $"{left} : (subcategory {subCategoryId.Value})";
            }

            var catName = sub.Category?.Name
                ?? (await this.categoryRepository.GetByIdAsync(sub.CategoryId).ConfigureAwait(false))?.Name
                ?? "Unknown";

            return $"{left} : {CategoryFormatter.Format(catName, sub.Name)}";
        }

        [HttpGet("sponsoredlistinginvoice/monthlyincomebarchart")]
        public async Task<IActionResult> MonthlyIncomeBarChart(
            DateTime startDate,
            DateTime endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;
            var invoices = await this.invoiceRepository.GetAllAsync();

            var filtered = invoices.Where(inv =>
                inv.PaymentStatus == PaymentStatus.Paid &&
                inv.CreateDate.Date >= startDate.Date &&
                inv.CreateDate.Date <= endDate.Date);

            if (sponsorshipType.HasValue)
            {
                filtered = filtered.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                filtered = filtered.Where(inv => inv.SubCategoryId == subCategoryId.Value);
            }

            var list = filtered.ToList();
            if (!list.Any())
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            var filterLabel = await this.BuildFilterLabelAsync(sponsorshipType, subCategoryId);
            var imageBytes = new InvoicePlotting()
                .CreateMonthlyIncomeBarChart(list, currency, filterLabel);

            return this.File(imageBytes, StringConstants.PngImage);
        }

        [HttpGet("sponsoredlistinginvoice/monthlyavgdailyrevenuechart")]
        public async Task<IActionResult> MonthlyAvgDailyRevenueChart(
            DateTime startDate,
            DateTime endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;

            var monthStart = new DateTime(startDate.Year, startDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEndUI = new DateTime(endDate.Year, endDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var invoices = await this.invoiceRepository.GetAllAsync();
            var paid = invoices.Where(i => i.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                paid = paid.Where(i => i.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                paid = paid.Where(i => i.SubCategoryId == subCategoryId.Value);
            }

            var list = paid.ToList();
            if (!list.Any())
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            var paidThrough = list.Max(i => i.CampaignEndDate.Date);
            var paidThroughMonth = new DateTime(paidThrough.Year, paidThrough.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEnd = paidThroughMonth > monthEndUI ? paidThroughMonth : monthEndUI;

            var filterLabel = await this.BuildFilterLabelAsync(sponsorshipType, subCategoryId);

            var bytes = new InvoicePlotting()
                .CreateMonthlyAvgDailyRevenueChart(list, currency, monthStart, monthEnd, filterLabel);

            return this.File(bytes, StringConstants.PngImage);
        }

        [HttpGet("sponsoredlistinginvoice/monthlyavgrevenuechart")]
        public async Task<IActionResult> MonthlyAvgRevenueChart(
            DateTime startDate,
            DateTime endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;

            var monthStart = new DateTime(startDate.Year, startDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEndUI = new DateTime(endDate.Year, endDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var invoices = await this.invoiceRepository.GetAllAsync();
            var paid = invoices.Where(i => i.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                paid = paid.Where(i => i.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                paid = paid.Where(i => i.SubCategoryId == subCategoryId.Value);
            }

            var list = paid.ToList();
            if (!list.Any())
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            var paidThrough = list.Max(i => i.CampaignEndDate.Date);
            var paidThroughMonth = new DateTime(paidThrough.Year, paidThrough.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEnd = paidThroughMonth > monthEndUI ? paidThroughMonth : monthEndUI;

            var filterLabel = await this.BuildFilterLabelAsync(sponsorshipType, subCategoryId);

            var bytes = new InvoicePlotting()
                .CreateMonthlyAvgRevenueChart(list, currency, monthStart, monthEnd, filterLabel);

            return this.File(bytes, StringConstants.PngImage);
        }

        // NEW: Churn report action
        [Route("sponsoredlistinginvoice/churn")]
        [HttpGet]
        public async Task<IActionResult> Churn(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            int? subCategoryId,
            int? categoryId,
            CancellationToken ct)
        {
            // defaults: last year, half-open [start, endOpen)
            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var windowStartUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var windowEndOpenUtc = new DateTime(to.Year, to.Month, to.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);

            // load dropdowns
            var sponsorshipTypeOptions = Enum.GetValues(typeof(SponsorshipType))
                .Cast<SponsorshipType>()
                .Where(st => st != SponsorshipType.Unknown)
                .Select(st => new SelectListItem
                {
                    Value = st.ToString(),
                    Text = st.ToString(),
                    Selected = sponsorshipType.HasValue && sponsorshipType.Value == st,
                })
                .Prepend(new SelectListItem { Value = string.Empty, Text = "All", Selected = !sponsorshipType.HasValue })
                .ToList();

            var categories = await this.categoryRepository.GetAllAsync().ConfigureAwait(false);
            var categoryOptions = categories
                .OrderBy(c => c.Name)
                .Select(c => new SelectListItem
                {
                    Value = c.CategoryId.ToString(),
                    Text = c.Name,
                    Selected = categoryId.HasValue && categoryId.Value == c.CategoryId,
                })
                .Prepend(new SelectListItem { Value = string.Empty, Text = "All Categories", Selected = !categoryId.HasValue })
                .ToList();

            var subcats = await this.subCategoryRepository.GetAllActiveSubCategoriesAsync().ConfigureAwait(false);
            var subCategoryOptions = subcats
                .OrderBy(s => s.Category.Name).ThenBy(s => s.Name)
                .Select(s => new SelectListItem
                {
                    Value = s.SubCategoryId.ToString(),
                    Text = CategoryFormatter.Format(s.Category.Name, s.Name),
                    Selected = subCategoryId.HasValue && subCategoryId.Value == s.SubCategoryId,
                })
                .Prepend(new SelectListItem { Value = string.Empty, Text = "All Subcategories", Selected = !subCategoryId.HasValue })
                .ToList();

            // compute churn
            var metrics = await this.churnService.GetChurnForWindowAsync(
                windowStartUtc,
                windowEndOpenUtc,
                sponsorshipType,
                subCategoryId,
                categoryId,
                ct).ConfigureAwait(false);

            // resolve names for activated / churned lists (small N, sequential is fine)
            var activatedRows = new List<DirectoryManager.Web.Models.Reports.ChurnActorRow>();
            foreach (var id in metrics.ActivatedDirectoryEntryIds ?? new List<int>())
            {
                var de = await this.directoryEntryRepository.GetByIdAsync(id).ConfigureAwait(false);
                activatedRows.Add(new DirectoryManager.Web.Models.Reports.ChurnActorRow
                {
                    DirectoryEntryId = id,
                    DirectoryEntryName = de?.Name ?? $"(#{id})",
                });
            }

            var churnedRows = new List<DirectoryManager.Web.Models.Reports.ChurnActorRow>();
            foreach (var id in metrics.ChurnedDirectoryEntryIds ?? new List<int>())
            {
                var de = await this.directoryEntryRepository.GetByIdAsync(id).ConfigureAwait(false);
                churnedRows.Add(new DirectoryManager.Web.Models.Reports.ChurnActorRow
                {
                    DirectoryEntryId = id,
                    DirectoryEntryName = de?.Name ?? $"(#{id})",
                });
            }

            var vm = new DirectoryManager.Web.Models.Reports.ChurnReportViewModel
            {
                WindowStartUtc = windowStartUtc,
                WindowEndOpenUtc = windowEndOpenUtc,
                SponsorshipType = sponsorshipType,
                SubCategoryId = subCategoryId,
                CategoryId = categoryId,

                SponsorshipTypeOptions = sponsorshipTypeOptions,
                SubCategoryOptions = subCategoryOptions,
                CategoryOptions = categoryOptions,

                ActiveAtStart = metrics.ActiveAtStart,
                ActivatedInWindow = metrics.ActivatedInWindow,
                ChurnedInWindow = metrics.ChurnedInWindow,
                ActiveAtEnd = metrics.ActiveAtEnd,
                UniqueActiveInWindow = metrics.UniqueActiveInWindow,
                ChurnRate = metrics.ChurnRate,

                Activated = activatedRows,
                Churned = churnedRows,
            };

            this.PageMeta().Title = "Churn Report";
            return this.View("Churn", vm);
        }

        // --- Subcategory Revenue Pie ---
        [HttpGet("sponsoredlistinginvoice/subcategory-revenue-pie")]
        public async Task<IActionResult> SubcategoryRevenuePieChart(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency)
        {
            var currency = displayCurrency ?? Currency.USD;

            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endUtc = new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc);

            var allPaid = (await this.invoiceRepository.GetAllAsync().ConfigureAwait(false))
                .Where(inv => inv.CreateDate >= startUtc
                           && inv.CreateDate <= endUtc
                           && inv.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                allPaid = allPaid.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            var matches = allPaid.Where(inv => inv.MatchesCurrency(currency)).ToList();

            var catsList = await this.categoryRepository.GetAllAsync().ConfigureAwait(false);
            var cats = catsList.ToDictionary(c => c.CategoryId, c => c.Name);

            // All subcategories, not just ones with live listings, so retired ones still get their name.
            var subsList = await this.subCategoryRepository.GetAllAsync().ConfigureAwait(false);
            var subs = subsList.ToDictionary(s => s.SubCategoryId, s => s.Name);
            var subToCat = subsList.ToDictionary(s => s.SubCategoryId, s => s.CategoryId);

            var chartBytes = new InvoicePlotting().CreateSubcategoryRevenuePieChart(matches, cats, subs, subToCat, currency);

            if (chartBytes == null || chartBytes.Length == 0)
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            return this.File(chartBytes, StringConstants.PngImage);
        }

        // --- Category Revenue Pie ---
        [HttpGet("sponsoredlistinginvoice/category-revenue-pie")]
        public async Task<IActionResult> CategoryRevenuePieChart(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency)
        {
            var currency = displayCurrency ?? Currency.USD;

            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endUtc = new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc);

            var allPaid = (await this.invoiceRepository.GetAllAsync().ConfigureAwait(false))
                .Where(inv => inv.CreateDate >= startUtc
                           && inv.CreateDate <= endUtc
                           && inv.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                allPaid = allPaid.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            var matches = allPaid.Where(inv => inv.MatchesCurrency(currency)).ToList();

            var catsList = await this.categoryRepository.GetAllAsync().ConfigureAwait(false);
            var cats = catsList.ToDictionary(c => c.CategoryId, c => c.Name);

            var subsList = await this.subCategoryRepository.GetAllAsync().ConfigureAwait(false);
            var subToCat = subsList.ToDictionary(s => s.SubCategoryId, s => s.CategoryId);

            var chartBytes = new InvoicePlotting().CreateCategoryRevenuePieChart(matches, cats, subToCat, currency);

            if (chartBytes == null || chartBytes.Length == 0)
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            return this.File(chartBytes, StringConstants.PngImage);
        }

        // --- Country Revenue Pie ---
        [HttpGet("sponsoredlistinginvoice/country-revenue-pie")]
        public async Task<IActionResult> CountryRevenuePieChart(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType,
            Currency? displayCurrency,
            int? subCategoryId)
        {
            var currency = displayCurrency ?? Currency.USD;

            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endUtc = new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc);

            var paid = (await this.invoiceRepository.GetAllAsync().ConfigureAwait(false))
                .Where(inv => inv.CreateDate >= startUtc
                           && inv.CreateDate <= endUtc
                           && inv.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                paid = paid.Where(inv => inv.SponsorshipType == sponsorshipType.Value);
            }

            if (subCategoryId.HasValue)
            {
                paid = paid.Where(inv => inv.SubCategoryId == subCategoryId.Value);
            }

            // Convert every paid invoice into the display currency so the pie matches the table.
            var chartBytes = new InvoicePlotting()
                .CreateCountryRevenuePieChart(paid.ToList(), currency);

            if (chartBytes == null || chartBytes.Length == 0)
            {
                const string svg = @"<svg xmlns='http://www.w3.org/2000/svg' width='400' height='100'>
  <rect width='100%' height='100%' fill='white'/>
  <text x='50%' y='50%' dominant-baseline='middle' text-anchor='middle'
        font-family='sans-serif' font-size='20' fill='black'>No results</text>
</svg>";
                return this.File(Encoding.UTF8.GetBytes(svg), "image/svg+xml");
            }

            return this.File(chartBytes, StringConstants.PngImage);
        }

        // The income forecast moved to the revenue section (/admin/revenue/forecast).
        [Route("sponsoredlistinginvoice/forecast")]
        [HttpGet]
        public IActionResult Forecast() => this.RedirectPermanent("~/admin/revenue/forecast");

        [Route("sponsoredlistinginvoice/subcategorybreakdown")]
        [HttpGet]
        public async Task<IActionResult> SubcategoryBreakdown(DateTime? startDate, DateTime? endDate)
        {
            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = startDate?.Date ?? now.AddYears(-defaultYears).Date;
            var to = endDate?.Date ?? now.Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endUtc = new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc);

            // 1) fetch & filter paid invoices in range
            var allPaid = (await this.invoiceRepository.GetAllAsync().ConfigureAwait(false))
                .Where(inv => inv.CreateDate >= startUtc
                           && inv.CreateDate <= endUtc
                           && inv.PaymentStatus == PaymentStatus.Paid)
                .ToList();

            // 2) load lookup maps
            var catsList = await this.categoryRepository.GetAllAsync().ConfigureAwait(false);
            var cats = catsList.ToDictionary(c => c.CategoryId, c => c.Name);

            var subsList = await this.subCategoryRepository.GetAllActiveSubCategoriesAsync().ConfigureAwait(false);
            var subsFull = subsList.ToDictionary(
                s => s.SubCategoryId,
                s => CategoryFormatter.Format(cats[s.CategoryId], s.Name));

            // 3) MAIN-SPONSOR breakdown by SubCategoryId, revenue + count
            var mainSet = allPaid.Where(i => i.SponsorshipType == SponsorshipType.MainSponsor && i.SubCategoryId.HasValue);
            var mainTotalRevenue = mainSet.Sum(i => i.Amount);

            var mainGroups = mainSet
                .GroupBy(i => i.SubCategoryId!.Value)
                .Select(g =>
                {
                    var rev = g.Sum(inv => inv.Amount);
                    var cnt = g.Count();
                    var name = subsFull.TryGetValue(g.Key, out var n) ? n : $"(Unknown {g.Key})";
                    var pct = mainTotalRevenue > 0
                                ? Math.Round(rev * 100m / mainTotalRevenue, 2)
                                : 0m;
                    return new BreakdownRow
                    {
                        Name = name,
                        Revenue = rev,
                        Count = cnt,
                        Percentage = pct
                    };
                })
                .OrderByDescending(r => r.Revenue)
                .ToList();

            // 4) SUBCATEGORY-SPONSOR breakdown by SubCategoryId
            var subSet = allPaid.Where(i => i.SponsorshipType == SponsorshipType.SubcategorySponsor && i.SubCategoryId.HasValue);
            var subTotalRevenue = subSet.Sum(i => i.Amount);

            var subGroups = subSet
                .GroupBy(i => i.SubCategoryId!.Value)
                .Select(g =>
                {
                    var rev = g.Sum(inv => inv.Amount);
                    var cnt = g.Count();
                    var name = subsFull.TryGetValue(g.Key, out var n) ? n : $"(Unknown {g.Key})";
                    var pct = subTotalRevenue > 0
                               ? Math.Round(rev * 100m / subTotalRevenue, 2)
                               : 0m;
                    return new BreakdownRow
                    {
                        Name = name,
                        Revenue = rev,
                        Count = cnt,
                        Percentage = pct
                    };
                })
                .OrderByDescending(r => r.Revenue)
                .ToList();

            // 5) CATEGORY-SPONSOR breakdown by SubCategoryId
            var catSet = allPaid.Where(i => i.SponsorshipType == SponsorshipType.CategorySponsor && i.SubCategoryId.HasValue);
            var catTotalRevenue = catSet.Sum(i => i.Amount);

            var catGroups = catSet
                .GroupBy(i => i.SubCategoryId!.Value)
                .Select(g =>
                {
                    var rev = g.Sum(inv => inv.Amount);
                    var cnt = g.Count();
                    var name = subsFull.TryGetValue(g.Key, out var n) ? n : $"(Unknown {g.Key})";
                    var pct = catTotalRevenue > 0
                               ? Math.Round(rev * 100m / catTotalRevenue, 2)
                               : 0m;
                    return new BreakdownRow
                    {
                        Name = name,
                        Revenue = rev,
                        Count = cnt,
                        Percentage = pct
                    };
                })
                .OrderByDescending(r => r.Revenue)
                .ToList();

            // 6) wrap in view‐model
            var vm = new BreakdownReportViewModel
            {
                StartDate = startUtc,
                EndDate = endUtc,
                MainSponsorBreakdown = mainGroups,
                SubcategoryBreakdown = subGroups,
                CategoryBreakdown = catGroups
            };

            return this.View(vm);
        }

        [HttpGet("sponsoredlistinginvoice/download-accountant-csv")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> DownloadAccountantCsv(
        DateTime? startDate,
        DateTime? endDate,
        SponsorshipType? sponsorshipType,
        bool costEqualsSalesPrice = true)
        {
            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endUtc = new DateTime(to.Year, to.Month, to.Day, 23, 59, 59, DateTimeKind.Utc);

            var fileName = $"Accountant_Crypto_PAID_{from.ToString(DirectoryManager.Common.Constants.StringConstants.CompactDateFormat)}_to_{to.ToString(DirectoryManager.Common.Constants.StringConstants.CompactDateFormat)}.csv";

            this.Response.ContentType = "text/csv; charset=utf-8";
            this.Response.Headers[HeaderNames.ContentDisposition] = $"attachment; filename=\"{fileName}\"";
            this.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            this.Response.Headers.Pragma = "no-cache";
            this.Response.Headers["X-Download-Options"] = "noopen";

            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            var bom = utf8.GetPreamble();
            if (bom.Length > 0)
            {
                await this.Response.Body.WriteAsync(bom, 0, bom.Length);
            }

            await using var writer = new StreamWriter(this.Response.Body, utf8, bufferSize: 64 * 1024, leaveOpen: true);

            static string D(DateTime utc) => utc.ToUniversalTime().ToString(DirectoryManager.Common.Constants.StringConstants.UsShortDateFormat, CultureInfo.InvariantCulture);
            static string N8(decimal v) => v.ToString("0.########", CultureInfo.InvariantCulture);
            static string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

            // Escapes a free-text CSV field: neutralizes spreadsheet formula injection (a leading
            // =, +, -, @, tab or CR is treated as a formula by Excel/Sheets) by prefixing a single
            // quote, then CSV-quotes if the value contains a comma, quote, or newline. Only needed
            // for free text (e.g. Description, which can embed a user-submitted listing name) —
            // the numeric/date columns are machine-formatted and safe.
            static string Csv(string? field)
            {
                var s = field ?? string.Empty;
                if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'))
                {
                    s = "'" + s;
                }

                if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
                {
                    s = "\"" + s.Replace("\"", "\"\"") + "\"";
                }

                return s;
            }

            await writer.WriteLineAsync("Quantity,Description,Sales Date,Purchase Date,Sales Price,Cost");

            try
            {
                int batch = 0;
                await foreach (var r in this.invoiceRepository.StreamPaidForAccountantAsync(startUtc, endUtc, sponsorshipType))
                {
                    var sales = r.SalesPrice;
                    var cost = costEqualsSalesPrice ? r.SalesPrice : 0m;

                    await writer.WriteLineAsync(string.Join(
                        ",",
                        N8(r.Quantity),
                        Csv(r.Description),
                        D(r.PaidDateUtc),
                        D(r.PaidDateUtc),
                        Money(sales),
                        Money(cost)));

                    if (++batch % 200 == 0)
                    {
                        await writer.FlushAsync();
                    }
                }

                await writer.FlushAsync();
            }
            catch (OperationCanceledException)
            { /* client canceled */
            }
            catch (IOException)
            { /* broken pipe */
            }

            return new EmptyResult();
        }

        [Route("sponsoredlistinginvoice/advertiserbreakdown")]
        [HttpGet]
        public async Task<IActionResult> AdvertiserBreakdown(
            DateTime? startDate,
            DateTime? endDate,
            SponsorshipType? sponsorshipType)
        {
            // Reporting window: half-open [start, endOpen)
            const int defaultYears = 1;
            var now = DateTime.UtcNow;
            var from = (startDate ?? now.AddYears(-defaultYears)).Date;
            var to = (endDate ?? now).Date;

            var startUtc = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc);
            var endOpenUtc = new DateTime(to.Year, to.Month, to.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);

            // Exclusive purchased days (minimum 1)
            static int ExclusivePurchasedDays(DateTime start, DateTime end)
            {
                var s = start.Date;
                var e = end.Date; // exclusive
                var d = (int)(e - s).TotalDays;
                return Math.Max(1, d);
            }

            // 1) Load invoices; PAID filter + optional sponsorship type
            var all = await this.invoiceRepository.GetAllAsync().ConfigureAwait(false);
            var paid = all.Where(i => i.PaymentStatus == PaymentStatus.Paid);

            if (sponsorshipType.HasValue)
            {
                paid = paid.Where(i => i.SponsorshipType == sponsorshipType.Value);
            }

            // 2) Keep only invoices whose CreateDate is inside the window (full recognition by invoice)
            var inWindow = paid.Where(i => i.CreateDate >= startUtc && i.CreateDate < endOpenUtc);

            // 3) Group by advertiser; sum full invoice Amount and sum purchased days (no proration)
            var grouped = inWindow
                .GroupBy(i => new { i.DirectoryEntryId, i.DirectoryEntry.Name })
                .Select(g =>
                {
                    var revenue = g.Sum(x => x.Amount);
                    var daysSum = g.Sum(x => ExclusivePurchasedDays(x.CampaignStartDate, x.CampaignEndDate));
                    var count = g.Count();

                    var revenueRounded = Math.Round(revenue, 2, MidpointRounding.AwayFromZero);
                    var avgPerDay = daysSum > 0
                        ? Math.Round(revenueRounded / daysSum, 2, MidpointRounding.AwayFromZero)
                        : 0m;

                    return new
                    {
                        g.Key.DirectoryEntryId,
                        g.Key.Name,
                        RevenueRounded = revenueRounded,
                        AvgPerDay = avgPerDay,
                        Count = count,
                        DaysSum = daysSum
                    };
                })
                .OrderByDescending(x => x.RevenueRounded)
                .ToList();

            var totalRevenueRounded = grouped.Sum(x => x.RevenueRounded);

            var rows = grouped.Select(x =>
                new AdvertiserBreakdownRow
                {
                    DirectoryEntryId = x.DirectoryEntryId,
                    DirectoryEntryName = x.Name,
                    Revenue = x.RevenueRounded,
                    Count = x.Count,
                    AveragePerDay = x.AvgPerDay,
                    Percentage = totalRevenueRounded > 0m
                        ? Math.Round(x.RevenueRounded * 100m / totalRevenueRounded, 2, MidpointRounding.AwayFromZero)
                        : 0m
                })
                .ToList();

            var options = Enum.GetValues(typeof(SponsorshipType))
                .Cast<SponsorshipType>()
                .Where(st => st != SponsorshipType.Unknown)
                .Select(st => new SelectListItem
                {
                    Value = st.ToString(),
                    Text = st.ToString(),
                    Selected = sponsorshipType.HasValue && sponsorshipType.Value == st
                })
                .Prepend(new SelectListItem { Value = "", Text = "All", Selected = !sponsorshipType.HasValue })
                .ToList();

            var vm = new AdvertiserBreakdownViewModel
            {
                StartDate = from,
                EndDate = to,
                SponsorshipType = sponsorshipType,
                SponsorshipTypeOptions = options,
                Rows = rows
            };

            return this.View(vm);
        }

        [Route("sponsoredlistinginvoice/advertiser")]
        [HttpGet]
        public async Task<IActionResult> Advertiser(int directoryEntryId, int page = 1, int pageSize = int.MaxValue)
        {
            var entry = await this.directoryEntryRepository.GetByIdAsync(directoryEntryId);
            if (entry == null)
            {
                return this.NotFound();
            }

            // Pull all invoices for this advertiser (all-time), then filter to PAID and page in-memory
            var (allInvoicesForEntry, _) = await this.invoiceRepository
                .GetInvoicesForDirectoryEntryAsync(directoryEntryId, page: 1, pageSize: int.MaxValue);

            var paid = allInvoicesForEntry
                .Where(i => i.PaymentStatus == PaymentStatus.Paid)
                .OrderByDescending(i => i.CreateDate)
                .ToList();

            var total = paid.Count;

            // ---- exclusive day math helper (min 1) ----
            static int ExclusivePurchasedDays(DateTime start, DateTime end)
            {
                var s = start.Date;
                var e = end.Date; // exclusive
                var d = (int)(e - s).TotalDays;
                return Math.Max(1, d);
            }

            // Totals for summary
            var totalPurchasedDays = paid.Sum(i => ExclusivePurchasedDays(i.CampaignStartDate, i.CampaignEndDate));
            var totalPaidAllTime = paid.Sum(i => i.Amount);

            var avgPerDayAllTime = totalPurchasedDays > 0
                ? Math.Round(totalPaidAllTime / totalPurchasedDays, 2, MidpointRounding.AwayFromZero)
                : 0m;

            // Page the rows
            var items = paid
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(i =>
                {
                    var days = ExclusivePurchasedDays(i.CampaignStartDate, i.CampaignEndDate);
                    var avg = Math.Round((double)(i.Amount / (decimal)days), 2, MidpointRounding.AwayFromZero);

                    return new DirectoryManager.Web.Models.Reports.AdvertiserInvoiceRow
                    {
                        SponsoredListingInvoiceId = i.SponsoredListingInvoiceId,
                        Amount = i.Amount,
                        Currency = i.Currency.ToString(),
                        CampaignStartDate = i.CampaignStartDate,
                        CampaignEndDate = i.CampaignEndDate,
                        AvgUsdPerDay = avg,
                        DaysPurchased = days,
                        SponsorshipType = i.SponsorshipType.ToString(),
                        PaymentStatus = i.PaymentStatus.ToString(),
                        CreateDate = i.CreateDate,
                    };
                })
                .ToList();

            var model = new DirectoryManager.Web.Models.Reports.AdvertiserInvoiceListViewModel
            {
                DirectoryEntryId = directoryEntryId,
                DirectoryEntryName = entry.Name,
                Page = page,
                PageSize = pageSize,
                TotalCount = total,
                TotalPaidAllTime = totalPaidAllTime,
                TotalPurchasedDaysExclusive = totalPurchasedDays,
                AverageUsdPerDayAllTime = avgPerDayAllTime,
                Rows = items
            };

            return this.View("AdvertiserInvoices", model);
        }

        // ---- helper for distinct calendar days across intervals (inclusive) ----
        private static int CountDistinctDays(List<(DateTime S, DateTime E)> ivals)
        {
            if (ivals == null || ivals.Count == 0)
            {
                return 0;
            }

            ivals.Sort((a, b) => a.S.CompareTo(b.S));

            var curS = ivals[0].S;
            var curE = ivals[0].E;
            long total = 0;

            for (int i = 1; i < ivals.Count; i++)
            {
                var (s, e) = ivals[i];

                // Merge if touching or overlapping (inclusive days)
                if (s <= curE.AddDays(1))
                {
                    if (e > curE)
                    {
                        curE = e;
                    }
                }
                else
                {
                    total += InclusiveDays(curS, curE);
                    curS = s;
                    curE = e;
                }
            }

            total += InclusiveDays(curS, curE);
            return (int)total;
        }

        // ---------- DAY-COUNT HELPERS (fix off-by-one) ----------
        private static int InclusiveDays(DateTime startUtc, DateTime endUtc)
        {
            // counts both start and end dates; clamps to >= 0
            var s = startUtc.Date;
            var eOpen = endUtc.Date.AddDays(1);
            var days = (int)(eOpen - s).TotalDays;
            return Math.Max(0, days);
        }

        /// <summary>
        /// The part of an invoice's amount that pays for days from <paramref name="asOfUtc"/> on.
        /// The campaign covers [start, endExclusive) — CampaignEndDate is start + offer days, so a
        /// 30-day campaign is 30 days, not 31 — and the amount is spread evenly per day.
        /// </summary>
        internal static decimal ProratedFutureAmount(
            decimal amount, DateTime campaignStartUtc, DateTime campaignEndExclusiveUtc, DateTime asOfUtc)
        {
            var start = campaignStartUtc.Date;
            var endExclusive = campaignEndExclusiveUtc.Date;
            var totalDays = (endExclusive - start).Days;
            if (totalDays <= 0)
            {
                return 0m;
            }

            var from = start > asOfUtc.Date ? start : asOfUtc.Date;
            var remainingDays = Math.Max(0, (endExclusive - from).Days);

            return amount / totalDays * remainingDays;
        }

        /// <summary>
        /// Average USD per unit of <paramref name="currency"/> across invoices that actually carry
        /// BOTH a USD amount and an amount in that currency (e.g. USD-priced invoices paid in XMR).
        /// Invoices paid in another currency are excluded from BOTH sums, so they can't skew the rate.
        /// </summary>
        internal static decimal? AverageUsdPerUnit(IEnumerable<SponsoredListingInvoice> invoices, Currency currency)
        {
            decimal sumUsd = 0m;
            decimal sumCur = 0m;

            foreach (var inv in invoices)
            {
                var usd = inv.AmountIn(Currency.USD);
                var cur = inv.AmountIn(currency);
                if (usd > 0m && cur > 0m)
                {
                    sumUsd += usd;
                    sumCur += cur;
                }
            }

            return sumUsd > 0m && sumCur > 0m ? sumUsd / sumCur : (decimal?)null;
        }

        private static string NormalizeCountryCode(string? countryCode) =>
            string.IsNullOrWhiteSpace(countryCode)
                ? "Unknown"
                : countryCode.Trim().ToUpperInvariant();

        private static string CountryDisplayName(string countryCode)
        {
            if (string.IsNullOrWhiteSpace(countryCode) ||
                countryCode.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                return "Unknown";
            }

            try
            {
                return new System.Globalization.RegionInfo(countryCode).EnglishName;
            }
            catch (ArgumentException)
            {
                // Not a valid ISO region code — show the raw code as-is.
                return countryCode;
            }
        }

        private static string FriendlySponsorship(SponsorshipType? st) =>
            st switch
            {
                SponsorshipType.MainSponsor => "Main Sponsor",
                SponsorshipType.CategorySponsor => "Category Sponsor",
                SponsorshipType.SubcategorySponsor => "Subcategory Sponsor",
                null => "All",
                _ => st?.ToString() ?? "All"
            };

        private async Task<string> BuildFilterLabelAsync(SponsorshipType? sponsorshipType, int? subCategoryId)
        {
            string left = FriendlySponsorship(sponsorshipType);

            if (!subCategoryId.HasValue)
            {
                return $"{left} : All";
            }

            var sub = (await this.subCategoryRepository.GetAllActiveSubCategoriesAsync().ConfigureAwait(false))
                        .FirstOrDefault(s => s.SubCategoryId == subCategoryId.Value);

            if (sub is null)
            {
                return $"{left} : (Unknown {subCategoryId.Value})";
            }

            string right = CategoryFormatter.Format(sub.Category?.Name ?? "Unknown", sub.Name);
            return $"{left} : {right}";
        }
    }
}