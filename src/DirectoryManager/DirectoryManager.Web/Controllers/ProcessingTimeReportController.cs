using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Activity;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Models.Reports;
using DirectoryManager.Web.Revenue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Controllers
{
    // Admin processing-time report: how long each kind of submission waited between being sent and
    // an admin acting on it, for a chosen range of submit dates.
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [Route("admin/processing-times")]
    public class ProcessingTimeReportController : BaseController
    {
        private const string DefaultPeriod = "last-90";

        private readonly IProcessingTimeRepository repository;

        public ProcessingTimeReportController(IProcessingTimeRepository repository, IMemoryCache cache)
            : base(cache)
        {
            this.repository = repository;
        }

        [HttpGet("")]
        public async Task<IActionResult> Index(string? period, DateTime? from, DateTime? to, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var range = RevenuePeriods.Resolve(string.IsNullOrWhiteSpace(period) ? DefaultPeriod : period, from, to, now);
            var items = await this.repository.GetProcessingTimesAsync(range.From, range.To, ct);

            return this.View(new ProcessingTimeReportViewModel
            {
                Period = range.Key,
                PeriodLabel = range.Label,
                From = range.From,
                To = range.To,
                PeriodOptions = RevenuePeriods.Options,
                Overall = ProcessingTimeReportBuilder.Stats(items, now),
                ByType = ProcessingTimeReportBuilder.ByType(items, now),
                ByMonth = ProcessingTimeReportBuilder.ByMonth(items, now),
            });
        }
    }
}
