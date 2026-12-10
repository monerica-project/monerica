using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class WalletTransactionRepository : IWalletTransactionRepository
    {
        private readonly IApplicationDbContext context;

        public WalletTransactionRepository(IApplicationDbContext context)
        {
            this.context = context;
        }

        public async Task<List<WalletTransaction>> GetAllAsync(CancellationToken ct = default)
        {
            return await this.context.WalletTransactions
                .AsNoTracking()
                .OrderByDescending(t => t.OccurredUtc)
                .ThenByDescending(t => t.WalletTransactionId)
                .ToListAsync(ct);
        }

        public async Task<bool> DeleteAsync(int walletTransactionId, CancellationToken ct = default)
        {
            return await this.context.WalletTransactions
                .Where(t => t.WalletTransactionId == walletTransactionId)
                .ExecuteDeleteAsync(ct) > 0;
        }

        public Task<int> DeleteAllAsync(CancellationToken ct = default) =>
            this.context.WalletTransactions.ExecuteDeleteAsync(ct);

        public async Task<(int Added, int Updated)> ImportAsync(IReadOnlyList<WalletTransaction> rows, CancellationToken ct = default)
        {
            if (rows.Count == 0)
            {
                return (0, 0);
            }

            var txIds = rows.Select(r => r.TxId).Distinct().ToList();
            var existing = await this.context.WalletTransactions
                .Where(t => txIds.Contains(t.TxId))
                .ToListAsync(ct);
            var byKey = existing.ToDictionary(t => Key(t.TxId, t.Direction, t.SubaddrAccount));

            int added = 0, updated = 0;
            var now = DateTime.UtcNow;
            foreach (var row in rows)
            {
                var key = Key(row.TxId, row.Direction, row.SubaddrAccount);
                if (byKey.TryGetValue(key, out var old))
                {
                    // A transaction that was pending in an earlier export now has its block.
                    if (old.BlockHeight == 0 && row.BlockHeight > 0)
                    {
                        old.BlockHeight = row.BlockHeight;
                        old.AmountXmr = row.AmountXmr;
                        old.FeeXmr = row.FeeXmr;
                        old.OccurredUtc = row.OccurredUtc;
                        updated++;
                    }

                    continue;
                }

                row.WalletTransactionId = 0;
                row.ImportedUtc = now;
                this.context.WalletTransactions.Add(row);
                byKey[key] = row;
                added++;
            }

            await this.context.SaveChangesAsync(ct);
            return (added, updated);
        }

        public async Task<List<WalletTransaction>> GetUnpricedIncomingAsync(CancellationToken ct = default)
        {
            return await this.context.WalletTransactions
                .AsNoTracking()
                .Where(t => t.Direction == WalletTxDirection.In && t.AmountUsd == null)
                .OrderBy(t => t.OccurredUtc)
                .ToListAsync(ct);
        }

        public async Task<bool> SetPriceAsync(int walletTransactionId, decimal xmrUsdPrice, string priceSource, CancellationToken ct = default)
        {
            var row = await this.context.WalletTransactions.FirstOrDefaultAsync(t => t.WalletTransactionId == walletTransactionId, ct);
            if (row is null || xmrUsdPrice <= 0)
            {
                return false;
            }

            row.XmrUsdPrice = Math.Round(xmrUsdPrice, 4);
            row.AmountUsd = Math.Round(row.AmountXmr * xmrUsdPrice, 2, MidpointRounding.AwayFromZero);
            row.PriceSource = priceSource;
            await this.context.SaveChangesAsync(ct);
            return true;
        }

        public async Task<bool> SetExcludedAsync(int walletTransactionId, bool excluded, CancellationToken ct = default)
        {
            var row = await this.context.WalletTransactions.FirstOrDefaultAsync(t => t.WalletTransactionId == walletTransactionId, ct);
            if (row is null)
            {
                return false;
            }

            row.ExcludedFromRevenue = excluded;
            await this.context.SaveChangesAsync(ct);
            return true;
        }

        private static string Key(string txId, WalletTxDirection direction, int account) =>
            $"{txId.ToLowerInvariant()}|{(int)direction}|{account}";
    }
}
