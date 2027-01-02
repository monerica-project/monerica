using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.TransferModels;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IDirectoryEntryReviewRepository
    {
        Task<DirectoryEntryReview?> GetByIdAsync(int id, CancellationToken ct = default);
        Task<List<DirectoryEntryReview>> ListAsync(int page = 1, int pageSize = 50, CancellationToken ct = default);
        Task<int> CountAsync(CancellationToken ct = default);
        Task AddAsync(DirectoryEntryReview entity, CancellationToken ct = default);
        Task UpdateAsync(DirectoryEntryReview entity, CancellationToken ct = default);
        Task DeleteAsync(int id, CancellationToken ct = default, string deletedBy = DirectoryManager.Data.Models.Reviews.DeletedReviewRecord.ByAdmin);

        // Optional helpers (leave if your model includes these fields; safe to remove if not)
        Task<List<DirectoryEntryReview>> ListForEntryAsync(int directoryEntryId, int page = 1, int pageSize = 50, CancellationToken ct = default);
        Task<double?> AverageRatingForEntryAsync(int directoryEntryId, CancellationToken ct = default);

        IQueryable<DirectoryEntryReview> Query();

        Task<List<DirectoryEntryReview>> ListApprovedForEntryAsync(int directoryEntryId, int page = 1, int pageSize = 50, CancellationToken ct = default);
        Task<double?> AverageRatingForEntryApprovedAsync(int directoryEntryId, CancellationToken ct = default);
        Task<List<DirectoryEntryReview>> ListByStatusAsync(ReviewModerationStatus status, int page = 1, int pageSize = 50, CancellationToken ct = default);
        Task<int> CountByStatusAsync(ReviewModerationStatus status, CancellationToken ct = default);
        Task SetModerationStatusAsync(int id, ReviewModerationStatus status, string reason, CancellationToken ct = default);
        Task ApproveAsync(int id, CancellationToken ct = default);
        Task RejectAsync(int id, string reason, CancellationToken ct = default);
        Task<Dictionary<int, DateTime>> GetLatestApprovedReviewDatesByEntryAsync(CancellationToken ct = default);
        Task<List<DirectoryEntryReview>> ListLatestApprovedAsync(int count = 10, CancellationToken ct = default);

        /// <summary>
        /// Problems reported in approved reviews of one listing: review-tag name → number of reviews
        /// carrying it, for tags at Warning level or worse (e.g. "Funds held", "KYC Issue"). Tags that
        /// describe the review itself ("suspicious") are left out.
        /// </summary>
        Task<Dictionary<string, int>> GetIssueTagCountsAsync(int directoryEntryId);

        /// <summary>Amount band (MinUsd/MaxUsd) of each approved review of a listing that states an amount.</summary>
        Task<List<(decimal? Min, decimal? Max)>> GetVerifiedOrderAmountBandsAsync(int directoryEntryId, CancellationToken ct = default);

        Task<Dictionary<int, RatingSummaryDto>> GetRatingSummariesAsync(IReadOnlyCollection<int> directoryEntryIds);

        /// <summary>Average approved rating per listing; listings with no rated reviews are left out.</summary>
        Task<Dictionary<int, double>> GetAverageRatingsAsync(IReadOnlyCollection<int> directoryEntryIds);
        public Task<DirectoryEntryReview?> GetWithTagsByIdAsync(int id, CancellationToken ct = default);
        Task<int> CountApprovedForEntryAsync(int directoryEntryId, CancellationToken ct);

        // Count of approved, RATED reviews INCLUDING the official review — matches the
        // denominator of AverageRatingForEntryApprovedAsync so aggregate rating + count stay
        // consistent (e.g. for the sponsored-listing ad feed, where the official review counts).
        Task<int> CountApprovedRatedIncludingOfficialForEntryAsync(int directoryEntryId, CancellationToken ct = default);

        Task<List<DirectoryEntryReview>> ListOfficialForEntryAsync(int directoryEntryId, CancellationToken ct);
        Task<Dictionary<int, int>> GetApprovedReviewCountsByEntryAsync(CancellationToken ct = default);
        Task<Dictionary<int, DateTime>> GetApprovedReviewLastModifiedByEntryAsync(CancellationToken ct = default);
        Task<Dictionary<int, ApprovedReviewStatsRow>> GetApprovedReviewStatsByEntryAsync(CancellationToken ct = default);

        Task<(int c1, int c2, int c3, int c4, int c5)> GetApprovedRatingCountsForEntryAsync(int directoryEntryId, CancellationToken ct);

        Task<Dictionary<int, int>> GetApprovedReviewPageMapAsync(IEnumerable<int> reviewIds, int pageSize, CancellationToken ct = default);

        Task<List<DirectoryEntryReview>> ListByAuthorFingerprintAsync(
            string fingerprint,
            int page,
            int pageSize,
            CancellationToken ct = default);

        Task<int> CountByAuthorFingerprintAsync(string fingerprint, CancellationToken ct = default);

        /// <summary>True when this PGP fingerprint already has at least one approved review.</summary>
        /// <returns>True when an approved review exists.</returns>
        Task<bool> HasApprovedByAuthorFingerprintAsync(string? fingerprint, CancellationToken ct = default);

        /// <summary>True when this PGP fingerprint has a review still waiting for a moderator (pending or flagged).</summary>
        /// <returns>True when a waiting review exists.</returns>
        Task<bool> HasWaitingByAuthorFingerprintAsync(string? fingerprint, CancellationToken ct = default);

        /// <summary>
        /// How many reviews of one listing, created since <paramref name="sinceUtc"/>, are still
        /// waiting for a moderator (pending or flagged).
        /// </summary>
        /// <returns>The number of waiting reviews.</returns>
        Task<int> CountWaitingForEntrySinceAsync(int directoryEntryId, DateTime sinceUtc, CancellationToken ct = default);

        Task<bool> DeleteOwnedAsync(int reviewId, string fingerprint, CancellationToken ct = default);

        Task<Dictionary<string, int>> GetApprovedReviewCountsByAuthorAsync(CancellationToken ct = default);
        Task EnsureTagAsync(int directoryEntryReviewId, int reviewTagId, CancellationToken ct);
        Task<bool> ExistsByBodyAsync(string body, int? excludeReviewId = null, CancellationToken ct = default);

        /// <summary>
        /// The public /reviews list: approved reviews on listings that are not Removed, filtered
        /// and sorted by <paramref name="filter"/>, <see cref="PublicReviewFilter.PageSize"/> per page.
        /// The page is clamped to the last page.
        /// </summary>
        Task<PagedResult<DirectoryEntryReview>> ListPublicAsync(PublicReviewFilter filter, CancellationToken ct = default);

        /// <summary>
        /// Approved reviews carrying a problem tag (<see cref="DirectoryManager.Data.Helpers.ProblemTagRule"/>)
        /// on listings that are not Removed, newest first, optionally only since <paramref name="sinceUtc"/>.
        /// </summary>
        Task<PagedResult<DirectoryEntryReview>> ListProblemReportsAsync(DateTime? sinceUtc, int page, int pageSize, CancellationToken ct = default);

        /// <summary>Approved reply counts per review id (reviews without replies are absent).</summary>
        Task<Dictionary<int, int>> GetApprovedReplyCountsAsync(IEnumerable<int> reviewIds, CancellationToken ct = default);
    }
}