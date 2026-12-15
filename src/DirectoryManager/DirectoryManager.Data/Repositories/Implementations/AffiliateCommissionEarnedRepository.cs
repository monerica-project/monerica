using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class AffiliateCommissionEarnedRepository : IAffiliateCommissionEarnedRepository
    {
        private readonly IApplicationDbContext context;

        public AffiliateCommissionEarnedRepository(IApplicationDbContext context)
        {
            this.context = context;
        }

        public async Task<AffiliateCommissionEarned?> GetByIdAsync(int affiliateCommissionId)
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Include(c => c.DirectoryEntry)
                .FirstOrDefaultAsync(c => c.AffiliateCommissionEarnedId == affiliateCommissionId);
        }

        public async Task<IEnumerable<AffiliateCommissionEarned>> GetAllAsync()
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Include(c => c.DirectoryEntry)
                .OrderByDescending(c => c.CommissionDate)
                .ToListAsync();
        }

        public async Task<(IEnumerable<AffiliateCommissionEarned> Items, int TotalCount)> GetPagedAsync(
            int page,
            int pageSize)
        {
            var query = this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Include(c => c.DirectoryEntry)
                .OrderByDescending(c => c.CommissionDate);

            var total = await query.CountAsync();

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return (items, total);
        }

        public async Task<(IEnumerable<AffiliateCommissionEarned> Items, int TotalCount)> GetPagedByDirectoryEntryAsync(
            int directoryEntryId,
            int page,
            int pageSize)
        {
            var query = this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Include(c => c.DirectoryEntry)
                .Where(c => c.DirectoryEntryId == directoryEntryId)
                .OrderByDescending(c => c.CommissionDate);

            var total = await query.CountAsync();

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return (items, total);
        }

        public async Task<(IEnumerable<AffiliateCommissionEarned> Items, int TotalCount)> GetPagedByDateRangeAsync(
            DateTime startDate,
            DateTime endDate,
            int page,
            int pageSize)
        {
            var query = this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Include(c => c.DirectoryEntry)
                .Where(c => c.CommissionDate >= startDate && c.CommissionDate <= endDate)
                .OrderByDescending(c => c.CommissionDate);

            var total = await query.CountAsync();

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return (items, total);
        }

        public async Task<(List<AffiliateCommissionEarned> Items, int TotalCount, decimal TotalUsd, IReadOnlyDictionary<Currency, decimal> CurrencyTotals)> GetPagedFilteredAsync(
            int? directoryEntryId,
            DateTime? startDate,
            DateTime? endDate,
            int page,
            int pageSize)
        {
            IQueryable<AffiliateCommissionEarned> query = this.context.AffiliateCommissionsEarned.AsNoTracking();

            if (directoryEntryId.HasValue && directoryEntryId.Value > 0)
            {
                query = query.Where(c => c.DirectoryEntryId == directoryEntryId.Value);
            }

            if (startDate.HasValue)
            {
                query = query.Where(c => c.CommissionDate >= startDate.Value);
            }

            if (endDate.HasValue)
            {
                query = query.Where(c => c.CommissionDate <= endDate.Value);
            }

            var total = await query.CountAsync();
            var totalUsd = await query.SumAsync(c => (decimal?)c.UsdValue) ?? 0m;
            var currencyTotals = await this.CurrencyTotalsAsync(query);

            var items = await query
                .Include(c => c.DirectoryEntry)
                .OrderByDescending(c => c.CommissionDate)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return (items, total, totalUsd, currencyTotals);
        }

        public async Task<decimal> GetTotalUsdValueAsync()
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .SumAsync(c => (decimal?)c.UsdValue) ?? 0m;
        }

        public async Task<decimal> GetTotalUsdValueByDirectoryEntryAsync(int directoryEntryId)
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Where(c => c.DirectoryEntryId == directoryEntryId)
                .SumAsync(c => (decimal?)c.UsdValue) ?? 0m;
        }

        public async Task<decimal> GetTotalUsdValueByDateRangeAsync(DateTime startDate, DateTime endDate)
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Where(c => c.CommissionDate >= startDate && c.CommissionDate <= endDate)
                .SumAsync(c => (decimal?)c.UsdValue) ?? 0m;
        }

        public async Task<IReadOnlyDictionary<Currency, decimal>> GetCurrencyTotalsAsync()
        {
            return await this.CurrencyTotalsAsync(this.context.AffiliateCommissionsEarned.AsNoTracking());
        }

        public async Task<IReadOnlyDictionary<Currency, decimal>> GetCurrencyTotalsByDirectoryEntryAsync(
            int directoryEntryId)
        {
            return await this.CurrencyTotalsAsync(this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Where(c => c.DirectoryEntryId == directoryEntryId));
        }

        public async Task<IReadOnlyDictionary<Currency, decimal>> GetCurrencyTotalsByDateRangeAsync(
            DateTime startDate,
            DateTime endDate)
        {
            return await this.CurrencyTotalsAsync(this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Where(c => c.CommissionDate >= startDate && c.CommissionDate <= endDate));
        }

        public async Task<IEnumerable<AffiliateCommissionEarnedTotal>> GetTotalsByDirectoryEntryAsync()
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .GroupBy(c => new { c.DirectoryEntryId, c.DirectoryEntry!.Name })
                .Select(g => new AffiliateCommissionEarnedTotal
                {
                    DirectoryEntryId = g.Key.DirectoryEntryId,
                    DirectoryEntryName = g.Key.Name,
                    TotalUsdValue = g.Sum(x => x.UsdValue),
                    CommissionCount = g.Count(),
                    FirstCommissionDate = g.Min(x => (DateTime?)x.CommissionDate),
                    LastCommissionDate = g.Max(x => (DateTime?)x.CommissionDate)
                })
                .OrderByDescending(t => t.TotalUsdValue)
                .ToListAsync();
        }

        public async Task<IEnumerable<AffiliateCommissionEarnedTotal>> GetTotalsByDirectoryEntryAsync(
            DateTime startDate,
            DateTime endDate)
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .Where(c => c.CommissionDate >= startDate && c.CommissionDate <= endDate)
                .GroupBy(c => new { c.DirectoryEntryId, c.DirectoryEntry!.Name })
                .Select(g => new AffiliateCommissionEarnedTotal
                {
                    DirectoryEntryId = g.Key.DirectoryEntryId,
                    DirectoryEntryName = g.Key.Name,
                    TotalUsdValue = g.Sum(x => x.UsdValue),
                    CommissionCount = g.Count(),
                    FirstCommissionDate = g.Min(x => (DateTime?)x.CommissionDate),
                    LastCommissionDate = g.Max(x => (DateTime?)x.CommissionDate)
                })
                .OrderByDescending(t => t.TotalUsdValue)
                .ToListAsync();
        }

        public async Task<List<AffiliateCommissionEarnedRow>> GetRowsAsync(
            DateTime? fromInclusive,
            DateTime? toExclusive,
            int? directoryEntryId = null)
        {
            var q = this.context.AffiliateCommissionsEarned.AsNoTracking();
            if (fromInclusive.HasValue)
            {
                var f = fromInclusive.Value;
                q = q.Where(c => c.CommissionDate >= f);
            }

            if (toExclusive.HasValue)
            {
                var t = toExclusive.Value;
                q = q.Where(c => c.CommissionDate < t);
            }

            if (directoryEntryId.HasValue)
            {
                var id = directoryEntryId.Value;
                q = q.Where(c => c.DirectoryEntryId == id);
            }

            return await q
                .OrderBy(c => c.CommissionDate)
                .Select(c => new AffiliateCommissionEarnedRow
                {
                    DirectoryEntryId = c.DirectoryEntryId,
                    DirectoryEntryName = c.DirectoryEntry != null ? c.DirectoryEntry.Name : string.Empty,
                    CommissionDate = c.CommissionDate,
                    UsdValue = c.UsdValue,
                })
                .ToListAsync();
        }

        public async Task<DateTime?> GetFirstCommissionDateAsync()
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .MinAsync(c => (DateTime?)c.CommissionDate);
        }

        public async Task<AffiliateCommissionEarned> CreateAsync(AffiliateCommissionEarned commission)
        {
            commission.CreateDate = DateTime.UtcNow;

            this.context.AffiliateCommissionsEarned.Add(commission);
            await this.context.SaveChangesAsync();

            return commission;
        }

        public async Task UpdateAsync(AffiliateCommissionEarned commission)
        {
            var existing = await this.context.AffiliateCommissionsEarned
                .FirstOrDefaultAsync(c => c.AffiliateCommissionEarnedId == commission.AffiliateCommissionEarnedId)
                ?? throw new InvalidOperationException(
                    $"AffiliateCommissionEarned with id {commission.AffiliateCommissionEarnedId} not found.");

            existing.DirectoryEntryId = commission.DirectoryEntryId;
            existing.CommissionDate = commission.CommissionDate;
            existing.UsdValue = commission.UsdValue;
            existing.PaymentCurrency = commission.PaymentCurrency;
            existing.PaymentCurrencyAmount = commission.PaymentCurrencyAmount;
            existing.TransactionId = commission.TransactionId;
            existing.Note = commission.Note;
            existing.UpdatedByUserId = commission.UpdatedByUserId;
            existing.UpdateDate = DateTime.UtcNow;

            await this.context.SaveChangesAsync();
        }

        public async Task DeleteAsync(int affiliateCommissionId)
        {
            var entity = await this.context.AffiliateCommissionsEarned
                .FirstOrDefaultAsync(c => c.AffiliateCommissionEarnedId == affiliateCommissionId);

            if (entity == null)
            {
                return;
            }

            this.context.AffiliateCommissionsEarned.Remove(entity);
            await this.context.SaveChangesAsync();
        }

        public async Task<bool> ExistsAsync(int affiliateCommissionId)
        {
            return await this.context.AffiliateCommissionsEarned
                .AsNoTracking()
                .AnyAsync(c => c.AffiliateCommissionEarnedId == affiliateCommissionId);
        }

        private async Task<IReadOnlyDictionary<Currency, decimal>> CurrencyTotalsAsync(
            IQueryable<AffiliateCommissionEarned> query)
        {
            var grouped = await query
                .GroupBy(c => c.PaymentCurrency)
                .Select(g => new { Currency = g.Key, Amount = g.Sum(x => x.PaymentCurrencyAmount) })
                .ToListAsync();

            return grouped.ToDictionary(g => g.Currency, g => g.Amount);
        }
    }
}