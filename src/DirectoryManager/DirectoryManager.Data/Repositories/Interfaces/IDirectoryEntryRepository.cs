using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IDirectoryEntryRepository
    {
        Task<DirectoryEntry?> GetByIdAsync(int directoryEntryId);
        Task<DirectoryEntry?> GetBySubCategoryAndKeyAsync(int subcategorydId, string directoryEntryKey);
        Task<DirectoryEntry?> GetByLinkAsync(string link);
        Task<DirectoryEntry?> GetByNameAsync(string name);

        /// <summary>
        /// Admin search: listings of ANY status whose name, key or any of their links contains the
        /// text (case-insensitive; "https://", "www." and a trailing "/" are ignored), or whose id is
        /// the number typed. Best matches first.
        /// </summary>
        Task<List<DirectoryEntry>> AdminSearchAsync(string query, int take = 200);
        Task<DirectoryEntry?> GetByNameAndSubcategoryAsync(string name, int subcategoryId);
        Task<IEnumerable<DirectoryEntry>> GetAllAsync();
        Task<IEnumerable<DirectoryEntry>> GetAllBySubCategoryIdAsync(int subCategoryId);
        Task<IEnumerable<DirectoryEntry>> GetAllowableAdvertisers();
        Task<IEnumerable<DirectoryEntry>> GetAllActiveEntries();
        Task CreateAsync(DirectoryEntry entry);
        Task UpdateAsync(DirectoryEntry entry);

        /// <summary>Saves the private admin notes of one listing. Kept apart from UpdateAsync so no other save path can clear them.</summary>
        Task SetAdminNotesAsync(int directoryEntryId, string? adminNotes);
        Task DeleteAsync(int directoryEntryId);
        DateTime GetLastRevisionDate();
        Task<IEnumerable<DirectoryEntry>> GetNewestRevisions(int count);
        Task<IEnumerable<GroupedDirectoryEntry>> GetNewestAdditionsGrouped(int numberOfDays);
        Task<IEnumerable<GroupedDirectoryEntry>> GetNewestAdditionsGrouped(int pageSize, int pageNumber);
        Task<IEnumerable<DirectoryEntry>> GetNewestAdditions(int count);
        Task<IEnumerable<DirectoryEntry>> GetActiveEntriesBySubcategoryAsync(int subCategoryId);
        Task<IEnumerable<DirectoryEntry>> GetActiveEntriesByCategoryAsync(int categoryId);
        Task<IEnumerable<DirectoryEntry>> GetAllEntitiesAndPropertiesAsync();
        Task<int> TotalActive();
        Task<Dictionary<int, DateTime>> GetLastModifiedDatesBySubCategoryAsync();
        Task<WeeklyDirectoryEntries> GetEntriesCreatedForPreviousWeekWithWeekKeyAsync();
        Task<MonthlyDirectoryEntries> GetEntriesCreatedForPreviousMonthWithMonthKeyAsync();
        Task<IEnumerable<DirectoryEntry>> GetActiveEntriesByStatusAsync(DirectoryStatus status);
        Task<PagedResult<DirectoryEntry>> SearchAsync(
            string term,
            int page,
            int pageSize);

        Task<PagedResult<DirectoryEntry>> ListEntriesByCategoryAsync(int categoryId, int page, int pageSize);

        Task<PagedResult<DirectoryEntry>> GetActiveEntriesBySubcategoryPagedAsync(
            int subCategoryId,
            int page,
            int pageSize);

        Task<IReadOnlyList<DirectoryEntryUrl>> GetAllIdsAndUrlsAsync();
        Task<int> CountByCategoryAsync(int categoryId);
        Task<int> CountBySubcategoryAsync(int subCategoryId);
        Task<Dictionary<int, int>> GetCategoryEntryCountsAsync();
        Task<Dictionary<int, int>> GetSubcategoryEntryCountsAsync();
        Task<PagedResult<CountryWithCount>> ListActiveCountriesWithCountsPagedAsync(int page, int pageSize);
        Task<PagedResult<DirectoryEntry>> ListActiveEntriesByCountryPagedAsync(string countryCode, int page, int pageSize);
        Task<DirectoryEntry?> GetByKey(string directoryEntryKey);

        Task<PagedResult<DirectoryEntry>> FilterAsync(DirectoryFilterQuery q);

        Task<List<IdNameOption>> ListCategoryOptionsAsync();
        Task<List<IdNameOption>> ListSubCategoryOptionsAsync(int categoryId);

        Task<List<string>> ListActiveCountryCodesAsync(CancellationToken ct = default);
        Task<PagedResult<DirectoryEntry>> SearchNonRemovedAsync(string query, int page, int pageSize);

        /// <summary>
        /// For a search that found nothing: the query with misspelled words corrected
        /// ("trocadr" → "trocador"), or null when there's no close match.
        /// </summary>
        Task<DirectoryManager.Data.Helpers.DirectorySearchEngine.Correction?> SuggestSearchCorrectionAsync(string query);

        /// <summary>Public search results with each one's ranking details (admin debug view).</summary>
        Task<List<DirectoryManager.Data.Helpers.DirectorySearchEngine.RankedResult>> ExplainSearchAsync(string query);

        /// <summary>The shared public search index (rebuilt when listings, reviews or problem reports change).</summary>
        Task<DirectoryManager.Data.Helpers.DirectorySearchEngine.SearchIndex> GetSearchIndexAsync();

        Task<Dictionary<int, DirectoryEntry>> GetByIdsAsync(IEnumerable<int> ids);

        Task<List<DirectoryEntrySitemapRow>> GetSitemapEntriesAsync(CancellationToken ct = default);
        Task<List<CountryCountRow>> GetActiveCountryCountsForSitemapAsync(CancellationToken ct = default);

        Task<PagedResult<DirectoryEntry>> SearchIncludingRemovedAsync(string query, int page, int pageSize);

        Task<PagedResult<DirectoryEntry>> SearchByAuthorPostsAsync(
            string authorQuery,
            int page,
            int pageSize,
            bool includeRemoved = false,
            CancellationToken ct = default);

        /// <summary>Admitted/Verified listings whose main OR additional subcategory is this one (Featured picker).</summary>
        Task<List<IdNameOption>> GetFeaturableForSubcategoryAsync(int subCategoryId);

        /// <summary>Admitted/Verified listings with a main OR additional subcategory in this category (Featured picker).</summary>
        Task<List<IdNameOption>> GetFeaturableForCategoryAsync(int categoryId);
    }
}
