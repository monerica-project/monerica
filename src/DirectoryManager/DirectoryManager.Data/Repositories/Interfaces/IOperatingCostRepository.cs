using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IOperatingCostRepository
    {
        Task<OperatingCost?> GetByIdAsync(int operatingCostId);

        /// <summary>Costs paid from <paramref name="fromUtc"/> up to, not including, <paramref name="toUtc"/>, newest first.</summary>
        Task<List<OperatingCost>> GetAsync(DateTime? fromUtc, DateTime? toUtc, OperatingCostCategory? category);

        /// <summary>Calendar years that have at least one cost, newest first.</summary>
        Task<List<int>> GetYearsAsync();

        /// <summary>Vendors used before, most used first, for the form's suggestions.</summary>
        Task<List<string>> GetVendorsAsync();

        Task CreateAsync(OperatingCost cost);

        Task<bool> UpdateAsync(OperatingCost cost);

        Task DeleteAsync(int operatingCostId);
    }
}
