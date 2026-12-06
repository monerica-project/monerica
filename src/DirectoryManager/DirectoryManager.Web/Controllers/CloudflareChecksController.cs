using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Web.Controllers
{
    /// <summary>Log of the weekly Cloudflare check (admin only).</summary>
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [Route("admin/cloudflare-checks")]
    public class CloudflareChecksController : Controller
    {
        private const int PageSize = 50;

        private readonly IApplicationDbContext db;

        public CloudflareChecksController(IApplicationDbContext db)
        {
            this.db = db;
        }

        [HttpGet("")]
        public async Task<IActionResult> Index([FromQuery] string? show, [FromQuery] int page = 1)
        {
            show = show is "all" or "failed" ? show : "changes";

            var live = this.db.DirectoryEntries.AsNoTracking().Where(e => e.DirectoryStatus != DirectoryStatus.Removed);
            var vm = new CloudflareChecksViewModel
            {
                Show = show,
                UsesCloudflare = await live.CountAsync(e => e.Cloudflare == CloudflareUsage.Yes),
                NoCloudflare = await live.CountAsync(e => e.Cloudflare == CloudflareUsage.No),
                NotChecked = await live.CountAsync(e => e.Cloudflare == CloudflareUsage.Unknown),
                LastRunUtc = await this.db.CloudflareCheckLogs.AsNoTracking().MaxAsync(l => (DateTime?)l.CheckedUtc),
            };

            var logs = this.db.CloudflareCheckLogs.AsNoTracking();
            logs = show switch
            {
                // A switch between Yes and No; the first answer for a listing is not a change.
                "changes" => logs.Where(l => l.Changed && l.Previous != CloudflareUsage.Unknown),
                "failed" => logs.Where(l => l.Result == CloudflareUsage.Unknown),
                _ => logs,
            };

            vm.Total = await logs.CountAsync();
            vm.Pages = Math.Max(1, (int)Math.Ceiling(vm.Total / (double)PageSize));
            vm.Page = Math.Clamp(page, 1, vm.Pages);

            vm.Rows = await (
                from l in logs
                join e in this.db.DirectoryEntries.AsNoTracking() on l.DirectoryEntryId equals e.DirectoryEntryId into je
                from e in je.DefaultIfEmpty()
                orderby l.CheckedUtc descending, l.CloudflareCheckLogId descending
                select new CloudflareCheckRow
                {
                    CheckedUtc = l.CheckedUtc,
                    DirectoryEntryId = l.DirectoryEntryId,
                    Name = e != null ? e.Name : "#" + l.DirectoryEntryId,
                    ProfilePath = e != null ? "/site/" + e.DirectoryEntryKey : null,
                    Host = l.Host,
                    Previous = l.Previous,
                    Result = l.Result,
                    Changed = l.Changed,
                    Evidence = l.Evidence,
                })
                .Skip((vm.Page - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync();

            return this.View(vm);
        }
    }
}
