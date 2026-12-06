using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.ViewComponents
{
    /// <summary>Home page line with the last 30 days of real directory activity (recounted hourly).</summary>
    public class ActivityStatViewComponent : ViewComponent
    {
        private const string CacheKey = "home:activity-line";
        private readonly IApplicationDbContext context;
        private readonly IMemoryCache cache;

        public ActivityStatViewComponent(IApplicationDbContext context, IMemoryCache cache)
        {
            this.context = context;
            this.cache = cache;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            if (!this.cache.TryGetValue(CacheKey, out string? line) || line == null)
            {
                var since = DateTime.UtcNow.AddDays(-ActivityLine.Days);

                int newListings = await this.context.DirectoryEntries
                    .CountAsync(e => e.CreateDate >= since && e.DirectoryStatus != DirectoryStatus.Removed);
                int updatedListings = await this.context.DirectoryEntriesAudit
                    .Where(a => a.UpdateDate >= since)
                    .Select(a => a.DirectoryEntryId)
                    .Distinct()
                    .CountAsync();
                int newReviews = await this.context.DirectoryEntryReviews
                    .CountAsync(r => r.CreateDate >= since && r.ModerationStatus == ReviewModerationStatus.Approved);

                line = ActivityLine.Build(newListings, updatedListings, newReviews);
                this.cache.Set(CacheKey, line, TimeSpan.FromHours(1));
            }

            return this.View("Default", line);
        }
    }
}
