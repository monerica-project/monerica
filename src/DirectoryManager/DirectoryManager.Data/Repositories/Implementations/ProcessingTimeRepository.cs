using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    /// <summary>
    /// Source for the admin processing-time report. The "handled" moment is the row's UpdateDate once
    /// its status has left the waiting state: moderation is the last thing that changes these rows.
    /// </summary>
    public class ProcessingTimeRepository : IProcessingTimeRepository
    {
        // NoteToAdmin prefixes written by the unattended checkers; not submitted by people.
        private const string SiteCheckerMarker = "(automated submission)";
        private const string DetailCheckerMarker = "[auto-detail-check";

        private readonly IApplicationDbContext context;

        public ProcessingTimeRepository(IApplicationDbContext context) => this.context = context;

        public async Task<List<ProcessingTimeItem>> GetProcessingTimesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
        {
            var items = new List<ProcessingTimeItem>();

            // A draft counts from the moment it was actually sent for review, not from when it was started.
            var submissions = await this.context.Submissions.AsNoTracking()
                .Where(s => (s.SubmittedUtc ?? s.CreateDate) >= fromUtc && (s.SubmittedUtc ?? s.CreateDate) < toUtc
                            && s.SubmissionStatus != SubmissionStatus.Preview
                            && s.SubmissionStatus != SubmissionStatus.Unknown
                            && (s.NoteToAdmin == null
                                || (!s.NoteToAdmin.StartsWith(SiteCheckerMarker) && !s.NoteToAdmin.StartsWith(DetailCheckerMarker))))
                .Select(s => new
                {
                    s.DirectoryEntryId,
                    s.CreateDate,
                    Submitted = s.SubmittedUtc ?? s.CreateDate,
                    s.UpdateDate,
                    s.SubmissionStatus,
                    EntryCreated = this.context.DirectoryEntries
                        .Where(d => d.DirectoryEntryId == s.DirectoryEntryId)
                        .Select(d => (DateTime?)d.CreateDate)
                        .FirstOrDefault(),
                })
                .ToListAsync(ct);

            items.AddRange(submissions.Select(s => Item(
                SiteActivityRepository.IsEdit(s.DirectoryEntryId, s.EntryCreated, s.CreateDate) ? SiteActivityType.ListingEdit : SiteActivityType.NewListing,
                s.Submitted,
                s.UpdateDate,
                waiting: s.SubmissionStatus == SubmissionStatus.Pending,
                canPublishUnreviewed: false)));

            items.AddRange((await this.context.DirectoryEntryReviews.AsNoTracking()
                    .Where(r => r.CreateDate >= fromUtc && r.CreateDate < toUtc)
                    .Select(r => new { r.CreateDate, r.UpdateDate, r.ModerationStatus })
                    .ToListAsync(ct))
                .Select(r => Item(SiteActivityType.Review, r.CreateDate, r.UpdateDate, IsWaiting(r.ModerationStatus), canPublishUnreviewed: true)));

            items.AddRange((await this.context.DirectoryEntryReviewComments.AsNoTracking()
                    .Where(c => c.CreateDate >= fromUtc && c.CreateDate < toUtc)
                    .Select(c => new { c.CreateDate, c.UpdateDate, c.ModerationStatus })
                    .ToListAsync(ct))
                .Select(c => Item(SiteActivityType.ReviewReply, c.CreateDate, c.UpdateDate, IsWaiting(c.ModerationStatus), canPublishUnreviewed: true)));

            items.AddRange((await this.context.ProblemReports.AsNoTracking()
                    .Where(p => p.CreateDate >= fromUtc && p.CreateDate < toUtc)
                    .Select(p => new { p.CreateDate, p.UpdateDate, p.Status })
                    .ToListAsync(ct))
                .Select(p => Item(SiteActivityType.ProblemReport, p.CreateDate, p.UpdateDate, p.Status == ProblemReportStatus.Pending, canPublishUnreviewed: false)));

            items.AddRange((await this.context.VerificationRequests.AsNoTracking()
                    .Where(v => v.CreateDate >= fromUtc && v.CreateDate < toUtc)
                    .Select(v => new { v.CreateDate, v.UpdateDate, v.Status })
                    .ToListAsync(ct))
                .Select(v => Item(SiteActivityType.VerificationRequest, v.CreateDate, v.UpdateDate, v.Status == VerificationRequestStatus.Pending, canPublishUnreviewed: false)));

            return items;
        }

        /// <summary>
        /// Turns one row into a report item. A waiting row has no handled time. A decided row is handled
        /// at its UpdateDate; a review or reply that was approved with no later change went live at once
        /// and never waited. A decided row with no UpdateDate otherwise counts as handled when submitted.
        /// </summary>
        /// <returns>The report item for the row.</returns>
        public static ProcessingTimeItem Item(SiteActivityType type, DateTime submittedUtc, DateTime? updatedUtc, bool waiting, bool canPublishUnreviewed)
        {
            if (waiting)
            {
                return new ProcessingTimeItem(type, submittedUtc, null);
            }

            if (updatedUtc == null)
            {
                return new ProcessingTimeItem(type, submittedUtc, submittedUtc, canPublishUnreviewed);
            }

            // Clock or import quirks can leave an update stamped before the submit time: never negative.
            return new ProcessingTimeItem(type, submittedUtc, updatedUtc < submittedUtc ? submittedUtc : updatedUtc);
        }

        private static bool IsWaiting(ReviewModerationStatus status) =>
            status != ReviewModerationStatus.Approved && status != ReviewModerationStatus.Rejected;
    }
}
