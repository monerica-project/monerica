using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class OperatingCostRepository : IOperatingCostRepository
    {
        private readonly IApplicationDbContext context;

        public OperatingCostRepository(IApplicationDbContext context)
        {
            this.context = context;
        }

        public async Task<OperatingCost?> GetByIdAsync(int operatingCostId)
        {
            return await this.context.OperatingCosts
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.OperatingCostId == operatingCostId);
        }

        public async Task<List<OperatingCost>> GetAsync(DateTime? fromUtc, DateTime? toUtc, OperatingCostCategory? category)
        {
            var query = this.context.OperatingCosts.AsNoTracking();

            if (fromUtc.HasValue)
            {
                query = query.Where(c => c.PaidDate >= fromUtc.Value);
            }

            if (toUtc.HasValue)
            {
                query = query.Where(c => c.PaidDate < toUtc.Value);
            }

            if (category.HasValue)
            {
                query = query.Where(c => c.Category == category.Value);
            }

            return await query
                .OrderByDescending(c => c.PaidDate)
                .ThenByDescending(c => c.OperatingCostId)
                .ToListAsync();
        }

        public async Task<List<int>> GetYearsAsync()
        {
            return await this.context.OperatingCosts
                .AsNoTracking()
                .Select(c => c.PaidDate.Year)
                .Distinct()
                .OrderByDescending(y => y)
                .ToListAsync();
        }

        public async Task<List<string>> GetVendorsAsync()
        {
            return await this.context.OperatingCosts
                .AsNoTracking()
                .GroupBy(c => c.Vendor)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key)
                .Select(g => g.Key)
                .Take(200)
                .ToListAsync();
        }

        public async Task CreateAsync(OperatingCost cost)
        {
            cost.CreateDate = DateTime.UtcNow;
            this.context.OperatingCosts.Add(cost);
            await this.context.SaveChangesAsync();
        }

        public async Task<bool> UpdateAsync(OperatingCost cost)
        {
            var existing = await this.context.OperatingCosts
                .FirstOrDefaultAsync(c => c.OperatingCostId == cost.OperatingCostId);
            if (existing == null)
            {
                return false;
            }

            existing.PaidDate = cost.PaidDate;
            existing.Category = cost.Category;
            existing.Vendor = cost.Vendor;
            existing.Description = cost.Description;
            existing.UsdAmount = cost.UsdAmount;
            existing.PaidWith = cost.PaidWith;
            existing.Frequency = cost.Frequency;
            existing.Reference = cost.Reference;
            existing.Note = cost.Note;
            existing.UpdatedByUserId = cost.UpdatedByUserId;
            existing.UpdateDate = DateTime.UtcNow;
            await this.context.SaveChangesAsync();
            return true;
        }

        public async Task DeleteAsync(int operatingCostId)
        {
            var existing = await this.context.OperatingCosts
                .FirstOrDefaultAsync(c => c.OperatingCostId == operatingCostId);
            if (existing != null)
            {
                this.context.OperatingCosts.Remove(existing);
                await this.context.SaveChangesAsync();
            }
        }
    }
}
