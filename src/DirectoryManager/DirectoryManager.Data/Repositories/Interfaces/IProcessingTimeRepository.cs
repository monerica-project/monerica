using DirectoryManager.Data.Models.TransferModels;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IProcessingTimeRepository
    {
        /// <summary>
        /// Everything people submitted in [fromUtc, toUtc) with the time an admin acted on it: listing
        /// submissions (new and edits), reviews, review replies, problem reports and verification
        /// requests. Drafts and the automated checkers' submissions are excluded.
        /// </summary>
        /// <returns>One item per submission, unsorted.</returns>
        Task<List<ProcessingTimeItem>> GetProcessingTimesAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);
    }
}
