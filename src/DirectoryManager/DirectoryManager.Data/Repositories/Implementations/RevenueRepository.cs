using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public class RevenueRepository : IRevenueRepository
    {
        private readonly IApplicationDbContext context;

        public RevenueRepository(IApplicationDbContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<List<RevenueItem>> GetOneTimeRevenueAsync(CancellationToken ct = default)
        {
            var items = new List<RevenueItem>();

            var video = await this.context.VideoSponsorOrders.AsNoTracking()
                .Where(o => (o.PaymentStatus == PaymentStatus.Paid || o.PaymentStatus == PaymentStatus.OverPayment)
                            && o.Currency == Currency.USD)
                .Select(o => new { Paid = o.PaidUtc ?? o.CreateDate, o.Amount, o.PaidAmount, o.PaidInCurrency })
                .ToListAsync(ct);
            items.AddRange(video.Select(o => new RevenueItem
            {
                Source = RevenueSource.VideoSponsorships,
                PaidUtc = o.Paid,
                AmountUsd = o.Amount,
                AmountXmr = o.PaidInCurrency == Currency.XMR && o.PaidAmount > 0 ? o.PaidAmount : null,
            }));

            var affiliate = await this.context.AffiliateCommissionsEarned.AsNoTracking()
                .Select(a => new { a.CommissionDate, a.UsdValue, a.PaymentCurrency, Amount = a.PaymentCurrencyAmount })
                .ToListAsync(ct);
            items.AddRange(affiliate.Select(a => new RevenueItem
            {
                Source = RevenueSource.AffiliateCommissions,
                PaidUtc = a.CommissionDate,
                AmountUsd = a.UsdValue,

                // Commissions received in XMR count at the XMR actually received in the XMR view.
                AmountXmr = a.PaymentCurrency == Currency.XMR && a.Amount > 0 ? a.Amount : null,
            }));

            var submissions = await this.context.Submissions.AsNoTracking()
                .Where(s => s.PaidUtc != null)
                .Select(s => new { Paid = s.PaidUtc!.Value, s.PaidUsd, s.PaidAmount, s.PaidCurrency, s.PaidXmr })
                .ToListAsync(ct);
            items.AddRange(submissions.Select(s => Donation(RevenueSource.SubmissionReviews, s.Paid, s.PaidUsd, s.PaidAmount, s.PaidCurrency, s.PaidXmr)));

            var verifications = await this.context.VerificationRequests.AsNoTracking()
                .Where(v => v.PaidUtc != null)
                .Select(v => new { Paid = v.PaidUtc!.Value, v.PaidUsd, v.PaidAmount, v.PaidCurrency, v.PaidXmr })
                .ToListAsync(ct);
            items.AddRange(verifications.Select(v => Donation(RevenueSource.VerificationReviews, v.Paid, v.PaidUsd, v.PaidAmount, v.PaidCurrency, v.PaidXmr)));

            var problems = await this.context.ProblemReports.AsNoTracking()
                .Where(p => p.PaidUtc != null)
                .Select(p => new { Paid = p.PaidUtc!.Value, p.PaidUsd, p.PaidAmount, p.PaidCurrency, p.PaidXmr })
                .ToListAsync(ct);
            items.AddRange(problems.Select(p => Donation(RevenueSource.ProblemReportReviews, p.Paid, p.PaidUsd, p.PaidAmount, p.PaidCurrency, p.PaidXmr)));

            // Money received in the Monero wallet (imported GUI exports), valued at that day's price.
            var wallet = await this.context.WalletTransactions.AsNoTracking()
                .Where(t => t.Direction == WalletTxDirection.In && !t.ExcludedFromRevenue)
                .Select(t => new { t.OccurredUtc, t.AmountXmr, t.AmountUsd })
                .ToListAsync(ct);
            items.AddRange(wallet.Select(t => new RevenueItem
            {
                Source = RevenueSource.WalletDonations,
                PaidUtc = t.OccurredUtc,
                AmountUsd = t.AmountUsd ?? 0m,
                MissingUsd = t.AmountUsd is null,
                AmountXmr = t.AmountXmr,
            }));

            return items;
        }

        private static RevenueItem Donation(RevenueSource source, DateTime paidUtc, decimal? usd, decimal? paidAmount, string? paidCurrency, decimal? paidXmr) => new()
        {
            Source = source,
            PaidUtc = paidUtc,
            AmountUsd = usd ?? 0m,
            MissingUsd = usd is null,
            AmountXmr = paidXmr is > 0 ? paidXmr
                : string.Equals(paidCurrency, "XMR", StringComparison.OrdinalIgnoreCase) && paidAmount > 0 ? paidAmount : null,
        };
    }
}
