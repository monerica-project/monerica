using System.Globalization;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Charting;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Forecasting;
using DirectoryManager.Web.Models.Reports;
using DirectoryManager.Web.Revenue;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Controllers
{
    // Admin revenue section: every income source by period (pie + monthly chart) and the
    // revenue forecast.
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [Route("admin/revenue")]
    public class RevenueController : BaseController
    {
        private const string ForecastCacheKeyPrefix = "admin-revenue-forecast:";
        private static readonly TimeSpan ForecastCacheFor = TimeSpan.FromMinutes(10);

        private readonly ISponsoredListingInvoiceRepository invoiceRepository;
        private readonly IRevenueRepository revenueRepository;
        private readonly ICategoryRepository categoryRepository;
        private readonly ISubcategoryRepository subcategoryRepository;
        private readonly IMemoryCache cache;
        private readonly IWalletTransactionRepository walletTransactions;
        private readonly DirectoryManager.Web.Services.Pricing.XmrPriceHistoryClient xmrPrices;

        public RevenueController(
            ISponsoredListingInvoiceRepository invoiceRepository,
            IRevenueRepository revenueRepository,
            ICategoryRepository categoryRepository,
            ISubcategoryRepository subcategoryRepository,
            IMemoryCache cache,
            IWalletTransactionRepository walletTransactions,
            DirectoryManager.Web.Services.Pricing.XmrPriceHistoryClient xmrPrices)
            : base(cache)
        {
            this.invoiceRepository = invoiceRepository;
            this.revenueRepository = revenueRepository;
            this.categoryRepository = categoryRepository;
            this.subcategoryRepository = subcategoryRepository;
            this.cache = cache;
            this.walletTransactions = walletTransactions;
            this.xmrPrices = xmrPrices;
        }

        // What the wallet actually received, from Monero GUI history exports (CSV) uploaded here.
        [HttpGet("wallet")]
        public async Task<IActionResult> Wallet(int page = 1, CancellationToken ct = default)
        {
            const int pageSize = 100;
            var rows = await this.walletTransactions.GetAllAsync(ct);
            var pages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)pageSize));
            page = Math.Clamp(page, 1, pages);
            return this.View(new WalletRevenueViewModel
            {
                Summary = WalletRevenueSummary.Build(rows),
                Recent = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
                TotalRows = rows.Count,
                Page = page,
                PageSize = pageSize,
            });
        }

        [HttpPost("wallet/{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> WalletDelete(int id, int page = 1, CancellationToken ct = default)
        {
            if (await this.walletTransactions.DeleteAsync(id, ct))
            {
                this.TempData["WalletImportMessage"] = "Deleted 1 transaction.";
            }

            return this.RedirectToAction(nameof(this.Wallet), new { page });
        }

        [HttpPost("wallet/delete-all")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> WalletDeleteAll(bool confirm, CancellationToken ct = default)
        {
            if (!confirm)
            {
                this.TempData["WalletImportError"] = "Tick the box to confirm before deleting everything.";
                return this.RedirectToAction(nameof(this.Wallet));
            }

            var deleted = await this.walletTransactions.DeleteAllAsync(ct);
            this.TempData["WalletImportMessage"] = $"Deleted all {deleted:N0} imported transactions. Import a CSV to start again.";
            return this.RedirectToAction(nameof(this.Wallet));
        }

        [HttpPost("wallet/import")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(25_000_000)]
        public async Task<IActionResult> WalletImport(IFormFile? file, CancellationToken ct = default)
        {
            if (file is null || file.Length == 0)
            {
                this.TempData["WalletImportError"] = "Choose the CSV file exported from the Monero GUI wallet first.";
                return this.RedirectToAction(nameof(this.Wallet));
            }

            MoneroGuiCsv.Result parsed;
            using (var reader = new StreamReader(file.OpenReadStream()))
            {
                parsed = MoneroGuiCsv.Parse(reader, Path.GetFileName(file.FileName));
            }

            if (parsed.Rows.Count == 0)
            {
                this.TempData["WalletImportError"] = "Nothing imported. " + string.Join(" ", parsed.Errors.Take(5));
                return this.RedirectToAction(nameof(this.Wallet));
            }

            var (added, updated) = await this.walletTransactions.ImportAsync(parsed.Rows, ct);
            var already = parsed.Rows.Count - added - updated;
            var (priced, unpriced) = await this.PriceWalletDonationsAsync(ct);
            var msg = $"Read {parsed.Rows.Count:N0} transactions: {added:N0} new, {updated:N0} updated (were pending), {already:N0} already imported. Priced {priced:N0} incoming payment(s) in USD.";
            if (unpriced > 0)
            {
                msg += $" {unpriced:N0} still have no price (no daily price near their date); enter one by hand below.";
            }
            if (parsed.Skipped > 0)
            {
                msg += $" Skipped {parsed.Skipped:N0} unreadable line(s): " + string.Join(" ", parsed.Errors.Take(3));
            }

            this.TempData["WalletImportMessage"] = msg;
            return this.RedirectToAction(nameof(this.Wallet));
        }

        [HttpPost("wallet/price-missing")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> WalletPriceMissing(CancellationToken ct = default)
        {
            var (priced, unpriced) = await this.PriceWalletDonationsAsync(ct);
            this.TempData["WalletImportMessage"] = $"Priced {priced:N0} incoming payment(s). {unpriced:N0} still have no price.";
            return this.RedirectToAction(nameof(this.Wallet));
        }

        // Manual price for a payment the price history doesn't cover (USD per 1 XMR that day).
        [HttpPost("wallet/{id:int}/price")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> WalletSetPrice(int id, string? usdPerXmr, int page = 1, CancellationToken ct = default)
        {
            if (decimal.TryParse(usdPerXmr?.Trim().TrimStart('$').Replace(",", string.Empty), NumberStyles.Number, CultureInfo.InvariantCulture, out var price)
                && price > 0 && price < 1_000_000)
            {
                await this.walletTransactions.SetPriceAsync(id, price, "manual", ct);
            }
            else
            {
                this.TempData["WalletImportError"] = "Enter the USD price of 1 XMR, for example 162.40.";
            }

            return this.Redirect(this.Url.Action(nameof(this.Wallet), new { page }) + "#tx-" + id);
        }

        [HttpPost("wallet/{id:int}/exclude")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> WalletExclude(int id, bool excluded, int page = 1, CancellationToken ct = default)
        {
            await this.walletTransactions.SetExcludedAsync(id, excluded, ct);
            return this.Redirect(this.Url.Action(nameof(this.Wallet), new { page }) + "#tx-" + id);
        }

        [HttpGet("")]
        public async Task<IActionResult> Index(string? period, DateTime? from, DateTime? to, RevenueBasis basis = RevenueBasis.Cash, string? currency = null, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var range = RevenuePeriods.Resolve(period, from, to, now);
            var inXmr = IsXmr(currency);
            var (invoices, oneTime) = await this.LoadAsync(ct);
            var (xmrInvoices, xmrOneTime) = ToXmr(invoices, oneTime);
            var (notXmrCount, notXmrUsd) = XmrRevenueConverter.NotPaidInXmr(invoices, oneTime, range.From, range.To);

            var usdReport = RevenueReportBuilder.Build(invoices, oneTime, range.From, range.To, basis, now);
            var xmrReport = RevenueReportBuilder.Build(xmrInvoices, xmrOneTime, range.From, range.To, basis, now, decimals: 8);
            var report = inXmr ? xmrReport : usdReport;

            if (range.Key == "all")
            {
                // "All time" starts at the first payment, not at the placeholder start date.
                var trimmed = RevenueReportBuilder.TrimLeadingEmptyMonths(report.Months);
                report.Months.Clear();
                report.Months.AddRange(trimmed);
            }

            return this.View(new RevenueReportViewModel
            {
                Period = range.Key,
                PeriodLabel = range.Label,
                From = range.From,
                To = range.To,
                Basis = basis,
                Report = report,
                PeriodOptions = RevenuePeriods.Options,
                ChartQuery = this.Request.QueryString.Value ?? string.Empty,
                MissingUsdCount = report.Totals.Sum(t => t.MissingUsdCount),
                InXmr = inXmr,
                OtherUnitTotal = inXmr ? usdReport.GrandTotal : xmrReport.GrandTotal,
                NotPaidInXmrCount = notXmrCount,
                NotPaidInXmrUsd = notXmrUsd,
                ChartMonths = inXmr
                    ? ChartMonths(xmrInvoices, xmrOneTime, range, basis, now)
                    : ChartMonths(invoices, oneTime, range, basis, now),
                ChartAveragePerMonth = inXmr
                    ? ChartAverage(xmrInvoices, xmrOneTime, range, now)
                    : ChartAverage(invoices, oneTime, range, now),
            });
        }

        [HttpGet("pie.png")]
        public async Task<IActionResult> Pie(string? period, DateTime? from, DateTime? to, RevenueBasis basis = RevenueBasis.Cash, string? currency = null, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var range = RevenuePeriods.Resolve(period, from, to, now);
            var inXmr = IsXmr(currency);
            var (invoices, oneTime) = await this.LoadInAsync(inXmr, ct);
            var report = RevenueReportBuilder.Build(invoices, oneTime, range.From, range.To, basis, now, decimals: inXmr ? 8 : 2);
            return this.Png(RevenuePlotting.Pie(report, inXmr));
        }

        // Monthly chart: the selected period when it spans 3+ months, otherwise the last 24 months.
        [HttpGet("monthly.png")]
        public async Task<IActionResult> Monthly(string? period, DateTime? from, DateTime? to, RevenueBasis basis = RevenueBasis.Cash, string? currency = null, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var range = RevenuePeriods.Resolve(period, from, to, now);
            var inXmr = IsXmr(currency);
            var (invoices, oneTime) = await this.LoadInAsync(inXmr, ct);

            var months = ChartMonths(invoices, oneTime, range, basis, now);
            var running = RevenueReportBuilder.RunningAverageEarnedPerMonth(invoices, oneTime, ChartStart(range, now), range.To, now, fromFirstPayment: range.Key == "all");
            return this.Png(RevenuePlotting.MonthlyStacked(months, basis, inXmr, ChartAverage(invoices, oneTime, range, now), running));
        }

        // The months shown in the monthly chart (and its table): the selected period when it
        // spans 3+ months, otherwise the last 24 months.
        private static List<RevenueMonth> ChartMonths(
            IReadOnlyList<SponsoredListingInvoice> invoices,
            IReadOnlyList<RevenueItem> oneTime,
            (string Key, string Label, DateTime From, DateTime To) range,
            RevenueBasis basis,
            DateTime now)
        {
            var start = ChartStart(range, now);
            var end = range.To > now ? now.Date.AddDays(1) : range.To;
            var months = RevenueReportBuilder.BuildMonths(invoices, oneTime, start, end, basis, now);
            return range.Key == "all" ? RevenueReportBuilder.TrimLeadingEmptyMonths(months) : months;
        }

        private static DateTime ChartStart((string Key, string Label, DateTime From, DateTime To) range, DateTime now) =>
            (range.To - range.From).TotalDays < 85
                ? new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-23)
                : range.From;

        // The dashed line on the monthly chart: average EARNED per month over the same months as
        // the bars, up to now (packages spread over the days they run, current month pro-rated).
        private static decimal ChartAverage(
            IReadOnlyList<SponsoredListingInvoice> invoices,
            IReadOnlyList<RevenueItem> oneTime,
            (string Key, string Label, DateTime From, DateTime To) range,
            DateTime now) =>
            RevenueReportBuilder.AverageEarnedPerMonth(invoices, oneTime, ChartStart(range, now), range.To, now, fromFirstPayment: range.Key == "all");

        [HttpGet("forecast")]
        public async Task<IActionResult> Forecast(int? horizonMonths, int? confidence, decimal? priceGrowth, string? stream, int? lookbackYears, CancellationToken ct = default)
        {
            var (horizon, conf, growth) = Normalize(horizonMonths, confidence, priceGrowth);
            var (firstPayment, maxYears) = await this.HistorySpanAsync(ct);
            var years = Math.Clamp(lookbackYears ?? 1, 1, maxYears);
            var f = await this.GetForecastAsync(horizon, conf, growth, years, ct);

            return this.View(new RevenueForecastViewModel
            {
                HorizonMonths = horizon,
                ConfidencePercent = conf,
                PriceGrowthPercent = growth,
                Result = f.Result,
                History = f.History,
                Advice = f.Advice,
                Stream = ParseStream(stream),
                LookbackYears = years,
                MaxLookbackYears = maxYears,
                FirstPaymentUtc = firstPayment,
            });
        }

        // "all" (or nothing) = every stream; otherwise one RevenueSource by name.
        private static RevenueSource? ParseStream(string? stream) =>
            Enum.TryParse<RevenueSource>(stream, true, out var s) && Enum.IsDefined(s) ? s : null;

        // First payment of any kind, and how many whole years (rounded up) of payments there are.
        private async Task<(DateTime? First, int Years)> HistorySpanAsync(CancellationToken ct)
        {
            var (invoices, oneTime) = await this.LoadAsync(ct);
            var dates = invoices.Select(i => i.CreateDate).Concat(oneTime.Select(i => i.PaidUtc)).ToList();
            if (dates.Count == 0)
            {
                return (null, 1);
            }

            var first = dates.Min();
            var years = (int)Math.Ceiling((DateTime.UtcNow - first).TotalDays / 365.25);
            return (first, Math.Max(1, years));
        }

        [HttpGet("forecast.png")]
        public async Task<IActionResult> ForecastChart(int? horizonMonths, int? confidence, decimal? priceGrowth, string? stream, int? lookbackYears, CancellationToken ct = default)
        {
            var (horizon, conf, growth) = Normalize(horizonMonths, confidence, priceGrowth);
            var (_, maxYears) = await this.HistorySpanAsync(ct);
            var f = await this.GetForecastAsync(horizon, conf, growth, Math.Clamp(lookbackYears ?? 1, 1, maxYears), ct);
            return this.Png(RevenuePlotting.ForecastByStream(f.History, f.Result, ParseStream(stream)));
        }

        [HttpGet("backtest/{monthsBack:int}.png")]
        public async Task<IActionResult> BacktestChart(int monthsBack, int? horizonMonths, int? confidence, decimal? priceGrowth, int? lookbackYears, CancellationToken ct = default)
        {
            var (horizon, conf, growth) = Normalize(horizonMonths, confidence, priceGrowth);
            var (_, maxYears) = await this.HistorySpanAsync(ct);
            var result = (await this.GetForecastAsync(horizon, conf, growth, Math.Clamp(lookbackYears ?? 1, 1, maxYears), ct)).Result;
            var bt = result.Backtests.FirstOrDefault(b =>
                ((DateTime.UtcNow.Year - b.AsOfUtc.Year) * 12) + DateTime.UtcNow.Month - b.AsOfUtc.Month == monthsBack);
            return bt is null ? this.NotFound() : this.Png(RevenuePlotting.Backtest(bt, result.Confidence));
        }

        private static (int Horizon, int Confidence, decimal PriceGrowth) Normalize(int? horizonMonths, int? confidence, decimal? priceGrowth) =>
            (Math.Clamp(horizonMonths ?? 12, 1, 24), Math.Clamp(confidence ?? 80, 50, 95), Math.Clamp(priceGrowth ?? 0m, -50m, 200m));

        private async Task<ForecastBundle> GetForecastAsync(int horizon, int confidencePct, decimal priceGrowthPct, int lookbackYears, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var key = $"{ForecastCacheKeyPrefix}{horizon}:{confidencePct}:{priceGrowthPct.ToString(CultureInfo.InvariantCulture)}:{lookbackYears}:{now.ToString(DirectoryManager.Common.Constants.StringConstants.CompactDateHourFormat)}";
            if (this.cache.TryGetValue(key, out ForecastBundle? cached) && cached != null)
            {
                return cached;
            }

            var (invoices, oneTime) = await this.LoadAsync(ct);
            var subcategories = await this.subcategoryRepository.GetAllAsync();
            var categories = await this.categoryRepository.GetAllAsync();

            var result = SponsorshipForecastModel.Run(
                invoices,
                oneTime,
                new SponsorshipForecastModel.Options
                {
                    AsOfUtc = now,
                    HorizonMonths = horizon,
                    Confidence = confidencePct / 100.0,
                    PriceGrowthPerYear = (double)priceGrowthPct / 100.0,
                    LookbackDays = lookbackYears * 365,
                    MainSlots = DirectoryManager.Common.Constants.IntegerConstants.MaxMainSponsoredListings,
                    CategorySlots = categories.Count() * DirectoryManager.Common.Constants.IntegerConstants.MaxCategorySponsoredListings,
                    SubcategorySlots = subcategories.Count(s => !s.SponsorshipDisabled)
                                       * DirectoryManager.Common.Constants.IntegerConstants.MaxSubcategorySponsoredListings,
                },
                now);

            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var history = RevenueReportBuilder.BuildMonths(
                invoices, oneTime, monthStart.AddMonths(-Math.Max(18, lookbackYears * 12)), monthStart, RevenueBasis.Earned, now);

            var analysis = SponsorshipIncomeAnalyzer.Analyze(invoices, Currency.USD, now);
            var value = new ForecastBundle(result, history, RevenueAdvice.Build(result, analysis));
            this.cache.Set(key, value, ForecastCacheFor);
            return value;
        }

        private static bool IsXmr(string? currency) =>
            string.Equals(currency, "xmr", StringComparison.OrdinalIgnoreCase);

        // Gives every unpriced incoming wallet payment a USD value from the daily XMR price on its day
        // (closest day within 3 if that day is missing; today's spot price for payments from the last day).
        private async Task<(int Priced, int Unpriced)> PriceWalletDonationsAsync(CancellationToken ct)
        {
            var todo = await this.walletTransactions.GetUnpricedIncomingAsync(ct);
            if (todo.Count == 0)
            {
                return (0, 0);
            }

            var prices = await this.xmrPrices.GetDailyAsync(
                todo.Min(t => t.OccurredUtc).Date.AddDays(-XmrDailyPrices.MaxNearbyDays),
                DateTime.UtcNow.Date,
                ct);
            decimal? spot = null;
            bool spotTried = false;
            int priced = 0;
            foreach (var t in todo)
            {
                var pick = XmrDailyPrices.PriceFor(t.OccurredUtc, prices);
                if (pick is null && t.OccurredUtc >= DateTime.UtcNow.AddDays(-1))
                {
                    if (!spotTried)
                    {
                        spot = await this.xmrPrices.GetCurrentAsync(ct);
                        spotTried = true;
                    }

                    if (spot is decimal s)
                    {
                        pick = (s, "spot");
                    }
                }

                if (pick is { } p && await this.walletTransactions.SetPriceAsync(t.WalletTransactionId, p.Price, p.Source, ct))
                {
                    priced++;
                }
            }

            return (priced, todo.Count - priced);
        }

        private static (List<SponsoredListingInvoice> Invoices, List<RevenueItem> OneTime) ToXmr(
            List<SponsoredListingInvoice> invoices, List<RevenueItem> oneTime) =>
            (XmrRevenueConverter.ConvertInvoices(invoices), XmrRevenueConverter.ConvertItems(oneTime));

        // Revenue inputs in the selected unit (XMR amounts replace the USD ones when inXmr).
        private async Task<(List<SponsoredListingInvoice> Invoices, List<RevenueItem> OneTime)> LoadInAsync(bool inXmr, CancellationToken ct)
        {
            var (invoices, oneTime) = await this.LoadAsync(ct);
            return inXmr ? ToXmr(invoices, oneTime) : (invoices, oneTime);
        }

        private async Task<(List<SponsoredListingInvoice> Invoices, List<RevenueItem> OneTime)> LoadAsync(CancellationToken ct)
        {
            var invoices = (await this.invoiceRepository.GetAllAsync())
                .Where(i => (i.PaymentStatus == PaymentStatus.Paid || i.PaymentStatus == PaymentStatus.OverPayment) && !i.IsTest)
                .ToList();
            var oneTime = await this.revenueRepository.GetOneTimeRevenueAsync(ct);
            return (invoices, oneTime);
        }

        private sealed record ForecastBundle(
            SponsorshipForecastModel.Result Result,
            List<RevenueMonth> History,
            List<ForecastAdvice> Advice);

        private FileContentResult Png(byte[] bytes)
        {
            this.Response.Headers.CacheControl = "private, max-age=60";
            return this.File(bytes, "image/png");
        }
    }
}
