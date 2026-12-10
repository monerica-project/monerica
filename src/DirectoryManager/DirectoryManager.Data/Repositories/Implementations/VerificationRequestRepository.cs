using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.VerificationRequests;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class VerificationRequestRepository : IVerificationRequestRepository
    {
        private readonly IApplicationDbContext context;

        public VerificationRequestRepository(IApplicationDbContext context) => this.context = context;

        private DbSet<VerificationRequest> Set => this.context.VerificationRequests;

        public async Task AddAsync(VerificationRequest entity, CancellationToken ct = default)
        {
            entity.CreateDate = DateTime.UtcNow;
            entity.UpdateDate = null;
            this.Set.Add(entity);
            await this.context.SaveChangesAsync(ct);
        }

        public async Task<VerificationRequest?> GetByIdAsync(int id, CancellationToken ct = default) =>
            await this.Set.FindAsync(new object[] { id }, ct);

        public async Task<VerificationRequest?> GetByTokenAsync(Guid token, CancellationToken ct = default) =>
            await this.Set.Include(x => x.DirectoryEntry)
                .FirstOrDefaultAsync(x => x.PaymentToken == token, ct);

        public async Task SetInvoiceIdAsync(int id, string invoiceId, CancellationToken ct = default)
        {
            var existing = await this.Set.FindAsync(new object[] { id }, ct);
            if (existing is null)
            {
                return;
            }

            existing.BtcPayInvoiceId = invoiceId;
            existing.UpdateDate = DateTime.UtcNow;
            await this.context.SaveChangesAsync(ct);
        }

        public async Task SetPaidAsync(int id, decimal? amount, string? currency, decimal? paidUsd, DateTime paidUtc, CancellationToken ct = default)
        {
            var existing = await this.Set.FindAsync(new object[] { id }, ct);
            if (existing is null || existing.PaidUtc is not null)
            {
                return;
            }

            existing.PaidUtc = paidUtc;
            existing.PaidAmount = amount;
            existing.PaidCurrency = currency;
            existing.PaidUsd = paidUsd;
            existing.UpdateDate = DateTime.UtcNow;
            await this.context.SaveChangesAsync(ct);
        }

        public async Task<List<VerificationRequest>> ListByStatusAsync(
            VerificationRequestStatus status, int page, int pageSize, CancellationToken ct = default)
        {
            if (page < 1)
            {
                page = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 50;
            }

            return await this.Set.AsNoTracking()
                .Where(x => x.Status == status)
                .Include(x => x.DirectoryEntry)
                .OrderByDescending(x => x.CreateDate)
                .ThenByDescending(x => x.VerificationRequestId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);
        }

        public Task<int> CountByStatusAsync(VerificationRequestStatus status, CancellationToken ct = default) =>
            this.Set.AsNoTracking().Where(x => x.Status == status).CountAsync(ct);

        public Task<List<VerificationRequest>> ListByDirectoryEntryAsync(int directoryEntryId, CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.DirectoryEntryId == directoryEntryId)
                .Include(x => x.DirectoryEntry)
                .OrderByDescending(x => x.CreateDate)
                .ThenByDescending(x => x.VerificationRequestId)
                .ToListAsync(ct);

        public Task<Dictionary<VerificationRequestStatus, int>> CountByDirectoryEntryAsync(int directoryEntryId, CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.DirectoryEntryId == directoryEntryId)
                .GroupBy(x => x.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

        public Task<DateTime?> GetNewestPendingUtcAsync(CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.Status == VerificationRequestStatus.Pending)
                .OrderByDescending(x => x.CreateDate)
                .Select(x => (DateTime?)x.CreateDate)
                .FirstOrDefaultAsync(ct);

        public Task<DateTime?> GetLastSubmissionUtcAsync(CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .OrderByDescending(x => x.CreateDate)
                .Select(x => (DateTime?)x.CreateDate)
                .FirstOrDefaultAsync(ct);

        public Task<List<DirectoryManager.Data.Models.TransferModels.PaidWaitingItem>> ListPaidPendingAsync(CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.Status == VerificationRequestStatus.Pending && x.PaidUtc != null)
                .OrderByDescending(x => x.PaidUtc)
                .Select(x => new DirectoryManager.Data.Models.TransferModels.PaidWaitingItem
                {
                    Id = x.VerificationRequestId, Name = x.DirectoryEntry.Name, PaidUtc = x.PaidUtc!.Value, Usd = x.PaidUsd, Xmr = x.PaidXmr, CreateDate = x.CreateDate,
                })
                .ToListAsync(ct);

        public Task<DateTime?> GetLastPaidUtcAsync(CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.PaidUtc != null)
                .OrderByDescending(x => x.PaidUtc)
                .Select(x => x.PaidUtc)
                .FirstOrDefaultAsync(ct);

        public async Task<(DateTime? PaidUtc, decimal? Usd, decimal? Xmr, int Id)> GetLastPaymentAsync(CancellationToken ct = default)
        {
            var last = await this.Set.AsNoTracking()
                .Where(x => x.PaidUtc != null)
                .OrderByDescending(x => x.PaidUtc)
                .Select(x => new { x.PaidUtc, x.PaidUsd, x.PaidXmr, x.VerificationRequestId })
                .FirstOrDefaultAsync(ct);
            return (last?.PaidUtc, last?.PaidUsd, last?.PaidXmr, last?.VerificationRequestId ?? 0);
        }

        public async Task SetStatusAsync(int id, VerificationRequestStatus status, CancellationToken ct = default)
        {
            var existing = await this.Set.FindAsync(new object[] { id }, ct);
            if (existing is null)
            {
                return;
            }

            existing.Status = status;
            existing.UpdateDate = DateTime.UtcNow;
            await this.context.SaveChangesAsync(ct);
        }

        public Task<List<string>> GetPaidInvoiceIdsMissingXmrAsync(CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId != null && x.BtcPayInvoiceId != string.Empty && x.PaidUtc != null && x.PaidXmr == null)
                .Select(x => x.BtcPayInvoiceId!)
                .ToListAsync(ct);

        public async Task<bool> SetPaidXmrByInvoiceIdAsync(string invoiceId, decimal paidXmr, CancellationToken ct = default)
        {
            var row = await this.Set.FirstOrDefaultAsync(x => x.BtcPayInvoiceId == invoiceId && x.PaidUtc != null, ct);
            if (row is null || paidXmr <= 0 || row.PaidXmr == paidXmr)
            {
                return false;
            }

            row.PaidXmr = paidXmr;
            await this.context.SaveChangesAsync(ct);
            return true;
        }

        public Task<List<string>> GetUnpaidInvoiceIdsAsync(DateTime? createdSinceUtc, CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId != null && x.BtcPayInvoiceId != string.Empty && x.PaidUtc == null)
                .Where(x => createdSinceUtc == null || x.CreateDate >= createdSinceUtc)
                .OrderByDescending(x => x.CreateDate)
                .Select(x => x.BtcPayInvoiceId!)
                .ToListAsync(ct);

        public Task<int?> GetUnpaidIdByInvoiceIdAsync(string invoiceId, CancellationToken ct = default) =>
            this.Set.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId == invoiceId && x.PaidUtc == null)
                .Select(x => (int?)x.VerificationRequestId)
                .FirstOrDefaultAsync(ct);
    }
}