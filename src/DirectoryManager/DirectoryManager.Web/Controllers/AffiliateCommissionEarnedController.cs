using DirectoryManager.Data.Constants;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Charting;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Models.AffiliateCommissionPaid;
using DirectoryManager.Web.Revenue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace DirectoryManager.Web.Controllers
{
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [Route("affiliatecommissionearned")]
    public class AffiliateCommissionEarnedController : Controller
    {
        private const int DefaultPageSize = 25;

        private readonly IAffiliateCommissionEarnedRepository commissionRepo;
        private readonly IDirectoryEntryRepository directoryEntryRepo;
        private readonly UserManager<ApplicationUser> userManager;

        public AffiliateCommissionEarnedController(
            IAffiliateCommissionEarnedRepository commissionRepo,
            IDirectoryEntryRepository directoryEntryRepo,
            UserManager<ApplicationUser> userManager)
        {
            this.commissionRepo = commissionRepo;
            this.directoryEntryRepo = directoryEntryRepo;
            this.userManager = userManager;
        }

        [HttpGet("")]
        [HttpGet("index")]
        public async Task<IActionResult> Index(
            int page = 1,
            int pageSize = DefaultPageSize,
            int? directoryEntryId = null,
            DateTime? startDate = null,
            DateTime? endDate = null,
            string? quickRange = null)
        {
            if (page < 1)
            {
                page = 1;
            }

            if (pageSize < 1 || pageSize > 200)
            {
                pageSize = DefaultPageSize;
            }

            // A quick-range preset (no-JS dropdown) overrides any posted start/end dates and
            // populates them, so the resolved dates also show in the date inputs.
            quickRange = ApplyQuickRange(quickRange, ref startDate, ref endDate);

            // A listing, a date range, or both together: the table, the totals and the chart
            // all use the same filter. A date typed without the other one still counts.
            if (endDate.HasValue && endDate.Value.TimeOfDay == TimeSpan.Zero)
            {
                endDate = endDate.Value.Date.AddDays(1).AddSeconds(-1);
            }

            var filtered = await this.commissionRepo.GetPagedFilteredAsync(
                directoryEntryId, UtcOrNull(startDate), UtcOrNull(endDate), page, pageSize);
            var items = filtered.Items;
            int totalCount = filtered.TotalCount;
            decimal totalUsd = filtered.TotalUsd;
            var currencyTotals = filtered.CurrencyTotals;

            var vm = new AffiliateCommissionEarnedListViewModel
            {
                Items = items.ToList(),
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalUsdValue = totalUsd,
                CurrencyTotals = currencyTotals,
                DirectoryEntryId = directoryEntryId,
                StartDate = startDate,
                EndDate = endDate,
                QuickRange = quickRange,
                DirectoryEntries = await this.BuildDirectoryEntrySelectListAsync(directoryEntryId)
            };

            return this.View(vm);
        }

        private static DateTime? UtcOrNull(DateTime? d) =>
            d.HasValue ? DateTime.SpecifyKind(d.Value, DateTimeKind.Utc) : null;

        /// <summary>
        /// Resolves a quick date-range preset into concrete start/end dates. Returns the
        /// normalized preset key (empty for a custom range). End date is end-of-today so the
        /// current day's commissions are included while the date input still shows today.
        /// </summary>
        private static string ApplyQuickRange(string? quickRange, ref DateTime? startDate, ref DateTime? endDate)
        {
            if (string.IsNullOrWhiteSpace(quickRange))
            {
                return string.Empty;
            }

            // The same named periods as /admin/revenue. Old links used two keys of their own.
            var key = quickRange.Trim().ToLowerInvariant() switch
            {
                "currentyear" => "ytd",
                "last1year" => "last-12",
                var k => k,
            };

            if (key == "custom" || !RevenuePeriods.Options.Any(o => o.Key == key))
            {
                return string.Empty;
            }

            var range = RevenuePeriods.Resolve(key, null, null, DateTime.UtcNow);
            startDate = range.From;
            endDate = range.To.AddSeconds(-1);
            return range.Key;
        }

        [HttpGet("totals")]
        public async Task<IActionResult> Totals(string? period = null, DateTime? from = null, DateTime? to = null, DateTime? startDate = null, DateTime? endDate = null)
        {
            // Same period picker as /admin/revenue and the pie chart. Old links carried
            // startDate/endDate; they still work as a custom range.
            if (string.IsNullOrWhiteSpace(period) && startDate.HasValue && endDate.HasValue)
            {
                period = "custom";
                from = startDate;
                to = endDate;
            }

            var (range, totals) = await this.LoadPieTotalsAsync(period, from, to);
            bool allTime = range.Key == "all";

            var vm = new AffiliateCommissionEarnedTotalsViewModel
            {
                Totals = totals,
                Period = range.Key,
                PeriodLabel = range.Label,
                PeriodOptions = RevenuePeriods.Options,
                StartDate = allTime ? null : range.From,
                EndDate = allTime ? null : range.To.AddDays(-1),
                GrandTotalUsd = totals.Sum(t => t.TotalUsdValue),
            };

            return this.View(vm);
        }

        // Pie chart of commission USD by listing, with the same period picker as /admin/revenue.
        [HttpGet("pie")]
        public async Task<IActionResult> Pie(string? period, DateTime? from, DateTime? to)
        {
            var (range, totals) = await this.LoadPieTotalsAsync(period, from, to);
            var vm = new AffiliateCommissionEarnedPieViewModel
            {
                Period = range.Key,
                PeriodLabel = range.Label,
                From = range.From,
                To = range.To,
                PeriodOptions = RevenuePeriods.Options,
                Totals = totals,
                GrandTotalUsd = totals.Sum(t => t.TotalUsdValue),
                ChartQuery = this.Request.QueryString.Value ?? string.Empty,
            };

            return this.View(vm);
        }

        [HttpGet("pie.png")]
        public async Task<IActionResult> PiePng(string? period, DateTime? from, DateTime? to)
        {
            var (_, totals) = await this.LoadPieTotalsAsync(period, from, to);
            this.Response.Headers.CacheControl = "private, max-age=60";
            return this.File(AffiliateCommissionPlotting.Pie(totals), "image/png");
        }

        // Commissions per month (bar chart) for a month range, with the listings behind them.
        // ?company=<DirectoryEntryId> narrows the chart and tables to one listing.
        [HttpGet("by-month")]
        public async Task<IActionResult> ByMonth(string? range, string? from, string? to, int? company)
        {
            var data = await this.LoadByMonthAsync(range, from, to, company);
            var first = data.FirstCommissionUtc;
            var current = AffiliateCommissionMonthlyReport.MonthOf(DateTime.UtcNow);
            var earliest = AffiliateCommissionMonthlyReport.MonthOf(first ?? current.AddMonths(-11));
            if (data.Report.Range.StartMonth < earliest)
            {
                earliest = data.Report.Range.StartMonth;
            }

            var monthOptions = new List<DateTime>();
            for (var m = current; m >= earliest && monthOptions.Count < 240; m = m.AddMonths(-1))
            {
                monthOptions.Add(m);
            }

            var vm = new AffiliateCommissionEarnedByMonthViewModel
            {
                Report = data.Report,
                MonthOptions = monthOptions,
                CompanyId = data.Report.CompanyId,
                CompanyName = data.CompanyName,
                Notices = data.Notices,
                RangeQuery = RangeQuery(data.Report.Range),
                ChartQuery = RangeQuery(data.Report.Range)
                    + (data.Report.CompanyId.HasValue ? "&company=" + data.Report.CompanyId.Value : string.Empty),
            };

            return this.View(vm);
        }

        [HttpGet("by-month.png")]
        public async Task<IActionResult> ByMonthPng(string? range, string? from, string? to, int? company)
        {
            var data = await this.LoadByMonthAsync(range, from, to, company);
            this.Response.Headers.CacheControl = "private, max-age=60";
            return this.File(AffiliateCommissionPlotting.MonthlyBars(data.Report, data.CompanyName), "image/png");
        }

        [HttpGet("create")]
        public async Task<IActionResult> Create(int? directoryEntryId = null)
        {
            var vm = new AffiliateCommissionEarnedEditViewModel
            {
                CommissionDate = DateTime.UtcNow,
                DirectoryEntryId = directoryEntryId ?? 0,
                DirectoryEntries = await this.BuildDirectoryEntrySelectListAsync(directoryEntryId),
                CurrencyOptions = this.BuildCurrencyOptions(null)
            };

            return this.View(vm);
        }

        [HttpPost("create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(AffiliateCommissionEarnedEditViewModel vm)
        {
            if (!this.ModelState.IsValid)
            {
                vm.DirectoryEntries = await this.BuildDirectoryEntrySelectListAsync(vm.DirectoryEntryId);
                vm.CurrencyOptions = this.BuildCurrencyOptions(vm.PaymentCurrency);
                return this.View(vm);
            }

            var userId = this.userManager.GetUserId(this.User) ?? string.Empty;

            var entity = new AffiliateCommissionEarned
            {
                DirectoryEntryId = vm.DirectoryEntryId,
                CommissionDate = vm.CommissionDate,
                UsdValue = vm.UsdValue,
                PaymentCurrency = vm.PaymentCurrency,
                PaymentCurrencyAmount = vm.PaymentCurrencyAmount,
                TransactionId = string.IsNullOrWhiteSpace(vm.TransactionId) ? null : vm.TransactionId.Trim(),
                Note = string.IsNullOrWhiteSpace(vm.Note) ? null : vm.Note.Trim(),
                CreatedByUserId = userId
            };

            await this.commissionRepo.CreateAsync(entity);

            this.TempData["Message"] = "Commission created.";
            return this.RedirectToAction(nameof(this.Index));
        }

        [HttpGet("edit/{id:int}")]
        public async Task<IActionResult> Edit(int id)
        {
            var existing = await this.commissionRepo.GetByIdAsync(id);
            if (existing == null)
            {
                return this.NotFound();
            }

            var vm = new AffiliateCommissionEarnedEditViewModel
            {
                AffiliateCommissionEarnedId = existing.AffiliateCommissionEarnedId,
                DirectoryEntryId = existing.DirectoryEntryId,
                CommissionDate = existing.CommissionDate,
                UsdValue = existing.UsdValue,
                PaymentCurrency = existing.PaymentCurrency,
                PaymentCurrencyAmount = existing.PaymentCurrencyAmount,
                TransactionId = existing.TransactionId,
                Note = existing.Note,
                DirectoryEntries = await this.BuildDirectoryEntrySelectListAsync(existing.DirectoryEntryId),
                CurrencyOptions = this.BuildCurrencyOptions(existing.PaymentCurrency)
            };

            return this.View(vm);
        }

        [HttpPost("edit/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, AffiliateCommissionEarnedEditViewModel vm)
        {
            if (id != vm.AffiliateCommissionEarnedId)
            {
                return this.BadRequest();
            }

            if (!this.ModelState.IsValid)
            {
                vm.DirectoryEntries = await this.BuildDirectoryEntrySelectListAsync(vm.DirectoryEntryId);
                vm.CurrencyOptions = this.BuildCurrencyOptions(vm.PaymentCurrency);
                return this.View(vm);
            }

            var existing = await this.commissionRepo.GetByIdAsync(id);
            if (existing == null)
            {
                return this.NotFound();
            }

            var userId = this.userManager.GetUserId(this.User) ?? string.Empty;

            existing.DirectoryEntryId = vm.DirectoryEntryId;
            existing.CommissionDate = vm.CommissionDate;
            existing.UsdValue = vm.UsdValue;
            existing.PaymentCurrency = vm.PaymentCurrency;
            existing.PaymentCurrencyAmount = vm.PaymentCurrencyAmount;
            existing.TransactionId = string.IsNullOrWhiteSpace(vm.TransactionId) ? null : vm.TransactionId.Trim();
            existing.Note = string.IsNullOrWhiteSpace(vm.Note) ? null : vm.Note.Trim();
            existing.UpdatedByUserId = userId;

            await this.commissionRepo.UpdateAsync(existing);

            this.TempData["Message"] = "Commission updated.";
            return this.RedirectToAction(nameof(this.Index));
        }

        [HttpGet("delete/{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var existing = await this.commissionRepo.GetByIdAsync(id);
            if (existing == null)
            {
                return this.NotFound();
            }

            return this.View(existing);
        }

        [HttpPost("delete/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            await this.commissionRepo.DeleteAsync(id);
            this.TempData["Message"] = "Commission deleted.";
            return this.RedirectToAction(nameof(this.Index));
        }

        private async Task<List<SelectListItem>> BuildDirectoryEntrySelectListAsync(int? selectedId)
        {
            var entries = await this.directoryEntryRepo.GetAllAsync();

            return entries
                .OrderBy(e => e.Name)
                .Select(e => new SelectListItem
                {
                    Value = e.DirectoryEntryId.ToString(),
                    Text = e.Name,
                    Selected = selectedId.HasValue && e.DirectoryEntryId == selectedId.Value
                })
                .ToList();
        }

        private List<SelectListItem> BuildCurrencyOptions(Currency? selected)
        {
            return Enum.GetValues<Currency>()
                .Select(c => new SelectListItem
                {
                    Value = ((int)c).ToString(),
                    Text = c.ToLabel(),
                    Selected = selected.HasValue && c == selected.Value
                })
                .ToList();
        }

        // range=key, plus the resolved months for a custom range (so links and the chart agree).
        private static string RangeQuery(AffiliateCommissionMonthlyReport.MonthRange r) =>
            r.Key == "custom"
                ? $"range=custom&from={AffiliateCommissionMonthlyReport.MonthKey(r.StartMonth)}&to={AffiliateCommissionMonthlyReport.MonthKey(r.EndMonth)}"
                : "range=" + r.Key;

        private async Task<(AffiliateCommissionMonthlyReport.Result Report, string? CompanyName, List<string> Notices, DateTime? FirstCommissionUtc)> LoadByMonthAsync(
            string? range, string? from, string? to, int? company)
        {
            var first = await this.commissionRepo.GetFirstCommissionDateAsync();
            var resolved = AffiliateCommissionMonthlyReport.ResolveRange(range, from, to, DateTime.UtcNow, first);
            var notices = resolved.Notices.ToList();

            int? companyId = null;
            string? companyName = null;
            if (company.HasValue && company.Value > 0)
            {
                var entry = await this.directoryEntryRepo.GetByIdAsync(company.Value);
                if (entry == null)
                {
                    notices.Add("That listing was not found; showing all listings.");
                }
                else
                {
                    companyId = entry.DirectoryEntryId;
                    companyName = entry.Name;
                }
            }

            var rows = await this.commissionRepo.GetRowsAsync(resolved.FromInclusive, resolved.ToExclusive, companyId);
            var report = AffiliateCommissionMonthlyReport.Build(rows, resolved, companyId);
            return (report, companyName, notices, first);
        }

        // "All time" is the default here: commissions are sparse, so a single month is often empty.
        private async Task<((string Key, string Label, DateTime From, DateTime To) Range, List<AffiliateCommissionEarnedTotal> Totals)> LoadPieTotalsAsync(
            string? period, DateTime? from, DateTime? to)
        {
            var range = RevenuePeriods.Resolve(string.IsNullOrWhiteSpace(period) ? "all" : period, from, to, DateTime.UtcNow);
            var totals = range.Key == "all"
                ? await this.commissionRepo.GetTotalsByDirectoryEntryAsync()
                : await this.commissionRepo.GetTotalsByDirectoryEntryAsync(range.From, range.To.AddTicks(-1));
            return (range, totals.ToList());
        }
    }
}