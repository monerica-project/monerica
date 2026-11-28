using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Services.Implementations
{
    /// <summary>
    /// Approves reviews whose order the AI order check fully confirmed (owner's request,
    /// 2026-11-26: "auto-approve those, only if they contain blacklist terms or you can't verify
    /// them do I need to review them"). The order-check job sets AiOrderAutoApprove only when
    /// every strict rule passed; this worker then applies the site's own text rules (blocked
    /// terms, links) and, when those pass too, adds the "Valid Order" and amount tags, approves
    /// the review and queues the public pages. Anything else stays Pending for the moderator.
    /// </summary>
    public class ReviewAutoApprover : BackgroundService
    {
        public const string ValidOrderSlug = "valid-order";
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(75);

        private readonly IServiceScopeFactory scopes;
        private readonly IConfiguration config;
        private readonly ILogger<ReviewAutoApprover> logger;

        public ReviewAutoApprover(IServiceScopeFactory scopes, IConfiguration config, ILogger<ReviewAutoApprover> logger)
        {
            this.scopes = scopes;
            this.config = config;
            this.logger = logger;
        }

        /// <summary>One pass over the reviews the order check marked. Returns how many were approved.</summary>
        public static async Task<int> RunOnceAsync(IServiceProvider services, ReviewAutoApproveOptions options, ILogger logger, CancellationToken ct)
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var marked = await db.DirectoryEntryReviews
                .Include(r => r.ReviewTags)
                .Where(r => r.AiOrderAutoApprove)
                .OrderBy(r => r.DirectoryEntryReviewId)
                .Take(20)
                .ToListAsync(ct);
            if (marked.Count == 0)
            {
                return 0;
            }

            var moderation = services.GetRequiredService<IUserContentModerationService>();
            var tagLinks = services.GetRequiredService<IDirectoryEntryReviewTagRepository>();
            var publish = services.GetRequiredService<IStaticPublishService>();
            var allTags = await services.GetRequiredService<IReviewTagRepository>().ListAllAsync(ct);
            var today = DateTime.UtcNow.Date;
            int approvedToday = await db.DirectoryEntryReviews.CountAsync(r => r.AutoApprovedUtc >= today, ct);
            int approved = 0;

            foreach (var review in marked)
            {
                ct.ThrowIfCancellationRequested();

                // The mark is used once, whatever happens next.
                review.AiOrderAutoApprove = false;
                string? left = null;
                if (!options.Enabled)
                {
                    left = "automatic approval is switched off";
                }
                else if (review.ModerationStatus != ReviewModerationStatus.Pending || review.IsOfficial)
                {
                    left = null; // already decided by a person; nothing to note
                    await db.SaveChangesAsync(ct);
                    continue;
                }
                else if (review.AiOrderCheckResult != AiOrderCheckResult.ChecksOut || string.IsNullOrWhiteSpace(review.OrderUrl))
                {
                    left = "the order no longer shows as checked";
                }
                else if (approvedToday >= options.DailyCap)
                {
                    left = $"the daily limit of {options.DailyCap} automatic approvals was reached";
                }
                else
                {
                    // Same text rules as when the review was written: a blocked term or a link in
                    // the title or text needs a person. Verification details are checked for
                    // blocked terms only (an order link there is normal).
                    var written = await moderation.EvaluateReviewAsync((review.Title + "\n" + review.Body).Trim(), ct);
                    var details = System.Text.RegularExpressions.Regex.Replace(review.OrderProofContext ?? string.Empty, @"\S*(://|www\.)\S*", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
                    var extra = await moderation.EvaluateReviewAsync("Verification details given by the reviewer for the order: " + details, ct);
                    if (!written.IsValid || written.NeedsManualReview)
                    {
                        left = "the review text contains a blocked term or a link";
                    }
                    else if (extra.NeedsManualReview)
                    {
                        left = "the verification details contain a blocked term";
                    }
                }

                if (left != null)
                {
                    review.AiOrderCheckDetails += $"{DateTime.UtcNow:HH:mm:ss} Not approved automatically: {left}.\n";
                    await db.SaveChangesAsync(ct);
                    logger.LogInformation("Review auto-approve: #{Id} left for the moderator ({Reason}).", review.DirectoryEntryReviewId, left);
                    continue;
                }

                // Tags: only what the order itself proves ("Valid Order" + the amount band).
                var names = (review.AiSuggestedTags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var proven = allTags.Where(t => t.IsEnabled && (t.IsMoneyBand || t.Slug == ValidOrderSlug) && names.Contains(t.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                var ids = review.ReviewTags.Select(t => t.ReviewTagId).ToHashSet();
                if (proven.Any(t => t.IsMoneyBand))
                {
                    ids.ExceptWith(allTags.Where(t => t.IsMoneyBand).Select(t => t.ReviewTagId));
                }

                ids.UnionWith(proven.Select(t => t.ReviewTagId));

                var now = DateTime.UtcNow;
                review.ModerationStatus = ReviewModerationStatus.Approved;
                review.RejectionReason = string.Empty;
                review.AutoApprovedUtc = now;
                review.UpdateDate = now;
                review.AiOrderCheckDetails += $"{now:HH:mm:ss} Approved automatically: the order check passed every rule and the text has no blocked terms or links.\n";
                await db.SaveChangesAsync(ct);
                await tagLinks.SetTagsForReviewAsync(review.DirectoryEntryReviewId, ids.OrderBy(i => i).ToArray(), "auto-approve", ct);
                await publish.EnqueueForReviewAsync(review.DirectoryEntryReviewId, "review approved automatically", ct);
                approvedToday++;
                approved++;
                logger.LogInformation("Review auto-approve: #{Id} approved.", review.DirectoryEntryReviewId);
            }

            if (approved > 0 && services.GetService<IMemoryCache>() is { } cache)
            {
                SponsorCacheHelper.ClearSponsorCaches(cache);
            }

            return approved;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(StartDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = this.scopes.CreateScope();
                    var options = this.config.GetSection(ReviewAutoApproveOptions.SectionName).Get<ReviewAutoApproveOptions>() ?? new ReviewAutoApproveOptions();
                    await RunOnceAsync(scope.ServiceProvider, options, this.logger, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    this.logger.LogWarning(ex, "Review auto-approve: pass failed; it is retried on the next pass.");
                }

                try
                {
                    await Task.Delay(Interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
