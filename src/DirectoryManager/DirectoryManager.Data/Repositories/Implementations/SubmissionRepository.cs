using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Helpers;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class SubmissionRepository : ISubmissionRepository
    {
        private readonly IApplicationDbContext context;

        public SubmissionRepository(IApplicationDbContext context)
        {
            this.context = context;
        }

        public async Task<IEnumerable<Submission>> GetAllAsync()
        {
            return await this.context.Submissions
                                 .OrderByDescending(x => x.CreateDate)
                                 .ToListAsync();
        }

        public async Task<Submission?> GetByIdAsync(int submissionId)
        {
            return await this.context.Submissions.FindAsync(submissionId);
        }

        public async Task<Submission?> GetByLinkAndStatusAsync(string link1, SubmissionStatus submissionStatus = SubmissionStatus.Pending)
        {
            if (string.IsNullOrWhiteSpace(link1))
            {
                return default;
            }

            return await this.context
                             .Submissions
                             .Where(x => x.Link == link1 && x.SubmissionStatus == submissionStatus)
                             .FirstOrDefaultAsync();
        }

        public async Task<Submission?> FindPendingDuplicateAsync(string? link, int? directoryEntryId, int? excludeSubmissionId)
        {
            var host = UrlHelper.TryGetHost(link);
            if (host is null && directoryEntryId is null)
            {
                return null;
            }

            // Narrow in SQL by entry id or host, then compare links exactly in memory
            // (https vs http, www., case and a trailing slash all count as the same link).
            var candidates = await this.context.Submissions
                .Where(x => x.SubmissionStatus == SubmissionStatus.Pending)
                .Where(x => excludeSubmissionId == null || x.SubmissionId != excludeSubmissionId)
                .Where(x => (directoryEntryId != null && x.DirectoryEntryId == directoryEntryId)
                         || (host != null && x.Link.ToLower().Contains(host)))
                .OrderBy(x => x.SubmissionId)
                .ToListAsync();

            return candidates.FirstOrDefault(x => directoryEntryId != null && x.DirectoryEntryId == directoryEntryId)
                ?? candidates.FirstOrDefault(x => UrlHelper.SameLink(x.Link, link));
        }

        public async Task<List<Submission>> ListOthersWithSameLinkAsync(int submissionId, string? link)
        {
            var host = UrlHelper.TryGetHost(link);
            if (host is null)
            {
                return new List<Submission>();
            }

            var candidates = await this.context.Submissions
                .Where(x => x.SubmissionId != submissionId
                         && x.SubmissionStatus != SubmissionStatus.Preview
                         && x.Link.ToLower().Contains(host))
                .OrderByDescending(x => x.SubmissionId)
                .Take(200)
                .ToListAsync();

            return candidates.Where(x => UrlHelper.SameLink(x.Link, link)).Take(20).ToList();
        }

        public async Task<bool> HasPendingWithNoteContainingAsync(int directoryEntryId, string? link, string noteFragment)
        {
            if (string.IsNullOrEmpty(noteFragment))
            {
                return false;
            }

            var hasLink = !string.IsNullOrWhiteSpace(link);

            return await this.context
                             .Submissions
                             .AnyAsync(x =>
                                 x.SubmissionStatus == SubmissionStatus.Pending &&
                                 ((directoryEntryId > 0 && x.DirectoryEntryId == directoryEntryId) ||
                                  (hasLink && x.Link == link)) &&
                                 // Automated proposals put their reason in NoteToAdmin (the public
                                 // Note is copied from the listing), so look in both.
                                 ((x.Note != null && x.Note.Contains(noteFragment)) ||
                                  (x.NoteToAdmin != null && x.NoteToAdmin.Contains(noteFragment))));
        }

        public async Task<List<Submission>> ListByDirectoryEntryAndStatusAsync(int directoryEntryId, SubmissionStatus submissionStatus)
        {
            return await this.context
                             .Submissions
                             .AsNoTracking()
                             .Where(x => x.DirectoryEntryId == directoryEntryId && x.SubmissionStatus == submissionStatus)
                             .OrderByDescending(x => x.CreateDate)
                             .ToListAsync();
        }

        public async Task<Submission> CreateAsync(Submission submission)
        {
            // Ensure only the ID is set for the foreign key, and EF does not track the SubCategory entity itself
            submission.SubCategory = null;
            submission.CreateDate = DateTime.UtcNow;
            await DirectoryManager.Data.Helpers.SubmissionContactCarry.FillFromListingAsync(this.context, submission);
            await this.context.Submissions.AddAsync(submission);
            await this.context.SaveChangesAsync();

            return submission;
        }

        public async Task UpdateAsync(Submission submission)
        {
            this.context.Submissions.Update(submission);
            await this.context.SaveChangesAsync();
        }

        public async Task DeleteAsync(int submissionId)
        {
            var submission = await this.GetByIdAsync(submissionId);
            if (submission != null)
            {
                this.context.Submissions.Remove(submission);
                await this.context.SaveChangesAsync();
            }
        }

        public async Task<int> GetByStatus(SubmissionStatus status)
        {
            return await this.context.Submissions
                                 .Where(x => x.SubmissionStatus == status)
                                 .CountAsync();
        }

        public async Task<List<Submission>> ListPendingForReviewAsync(CancellationToken ct = default)
        {
            return await this.context.Submissions
                                 .Include(x => x.SubCategory)
                                 .ThenInclude(x => x!.Category)
                                 .Where(x => x.SubmissionStatus == SubmissionStatus.Pending)
                                 .OrderByDescending(x => x.SubmissionId)
                                 .ToListAsync(ct);
        }

        public async Task<int> CountAiReviewsSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
        {
            return await this.context.Submissions
                                 .CountAsync(x => x.ReviewedUtc >= sinceUtc && x.ReviewModel != null, ct);
        }

        public async Task<Submission?> GetByPaymentTokenAsync(Guid token)
        {
            return await this.context.Submissions
                                 .FirstOrDefaultAsync(x => x.PaymentToken == token);
        }

        public async Task SetInvoiceIdAsync(int submissionId, string invoiceId)
        {
            var submission = await this.GetByIdAsync(submissionId);
            if (submission == null)
            {
                return;
            }

            submission.BtcPayInvoiceId = invoiceId;
            await this.context.SaveChangesAsync();
        }

        public async Task SetPaidAsync(int submissionId, decimal? amount, string? currency, decimal? paidUsd, DateTime paidUtc)
        {
            var submission = await this.GetByIdAsync(submissionId);
            if (submission == null || submission.PaidUtc != null)
            {
                return; // already recorded — don't overwrite
            }

            submission.PaidUtc = paidUtc;
            submission.PaidAmount = amount;
            submission.PaidCurrency = currency;
            submission.PaidUsd = paidUsd;
            await this.context.SaveChangesAsync();
        }

        public Task<DateTime?> GetLastSubmissionUtcAsync(CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .OrderByDescending(s => s.CreateDate)
                .Select(s => (DateTime?)s.CreateDate)
                .FirstOrDefaultAsync(ct);

        // "Waiting since" counts from when the submission was sent, not when it was first drafted:
        // one left in Preview for a day and then sent (or auto-sent) only starts waiting at that point.
        public Task<DateTime?> GetNewestPendingUtcAsync(CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(s => s.SubmissionStatus == SubmissionStatus.Pending)
                .OrderByDescending(s => s.SubmittedUtc ?? s.CreateDate)
                .Select(s => (DateTime?)(s.SubmittedUtc ?? s.CreateDate))
                .FirstOrDefaultAsync(ct);

        public Task<List<DirectoryManager.Data.Models.TransferModels.PaidWaitingItem>> ListPaidPendingAsync(CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(s => s.SubmissionStatus == SubmissionStatus.Pending && s.PaidUtc != null)
                .OrderByDescending(s => s.PaidUtc)
                .Select(s => new DirectoryManager.Data.Models.TransferModels.PaidWaitingItem
                {
                    Id = s.SubmissionId, Name = s.Name, PaidUtc = s.PaidUtc!.Value, Usd = s.PaidUsd, Xmr = s.PaidXmr, CreateDate = s.CreateDate,
                })
                .ToListAsync(ct);

        public Task<DateTime?> GetLastPaidUtcAsync(CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(s => s.PaidUtc != null)
                .OrderByDescending(s => s.PaidUtc)
                .Select(s => s.PaidUtc)
                .FirstOrDefaultAsync(ct);

        public async Task<(DateTime? PaidUtc, decimal? Usd, decimal? Xmr, int Id)> GetLastPaymentAsync(CancellationToken ct = default)
        {
            var last = await this.context.Submissions.AsNoTracking()
                .Where(s => s.PaidUtc != null)
                .OrderByDescending(s => s.PaidUtc)
                .Select(s => new { s.PaidUtc, s.PaidUsd, s.PaidXmr, s.SubmissionId })
                .FirstOrDefaultAsync(ct);
            return (last?.PaidUtc, last?.PaidUsd, last?.PaidXmr, last?.SubmissionId ?? 0);
        }

        public Task<List<string>> GetPaidInvoiceIdsMissingXmrAsync(CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId != null && x.BtcPayInvoiceId != string.Empty && x.PaidUtc != null && x.PaidXmr == null)
                .Select(x => x.BtcPayInvoiceId!)
                .ToListAsync(ct);

        public async Task<bool> SetPaidXmrByInvoiceIdAsync(string invoiceId, decimal paidXmr, CancellationToken ct = default)
        {
            var row = await this.context.Submissions.FirstOrDefaultAsync(x => x.BtcPayInvoiceId == invoiceId && x.PaidUtc != null, ct);
            if (row is null || paidXmr <= 0 || row.PaidXmr == paidXmr)
            {
                return false;
            }

            row.PaidXmr = paidXmr;
            await this.context.SaveChangesAsync(ct);
            return true;
        }

        public Task<List<string>> GetUnpaidInvoiceIdsAsync(DateTime? createdSinceUtc, CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId != null && x.BtcPayInvoiceId != string.Empty && x.PaidUtc == null)
                .Where(x => createdSinceUtc == null || x.CreateDate >= createdSinceUtc)
                .OrderByDescending(x => x.CreateDate)
                .Select(x => x.BtcPayInvoiceId!)
                .ToListAsync(ct);

        public Task<int?> GetUnpaidIdByInvoiceIdAsync(string invoiceId, CancellationToken ct = default) =>
            this.context.Submissions.AsNoTracking()
                .Where(x => x.BtcPayInvoiceId == invoiceId && x.PaidUtc == null)
                .Select(x => (int?)x.SubmissionId)
                .FirstOrDefaultAsync(ct);
    }
}