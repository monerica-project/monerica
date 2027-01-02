using BtcPayServer.API.Interfaces;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Web.Services.Implementations
{
    /// <summary>
    /// Tidies up BTCPay: an invoice paid after its timer ran out stays "Expired" there forever,
    /// even once this site has counted it as paid. Every few minutes this marks those as settled.
    /// Only invoices this site already records as PAID, with every payment confirmed, are touched.
    /// </summary>
    public class PaidExpiredInvoiceCloser : BackgroundService
    {
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan RecentWindow = TimeSpan.FromDays(14);
        private static readonly TimeSpan RefusedInterval = TimeSpan.FromHours(6);
        private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(100);

        private readonly IServiceScopeFactory scopes;
        private readonly ILogger<PaidExpiredInvoiceCloser> logger;

        public PaidExpiredInvoiceCloser(IServiceScopeFactory scopes, ILogger<PaidExpiredInvoiceCloser> logger)
        {
            this.scopes = scopes;
            this.logger = logger;
        }

        /// <summary>One pass over the stores.</summary>
        /// <returns>How many were marked, and whether BTCPay refused (API key without permission).</returns>
        public static async Task<Result> CloseAsync(
            IBtcPayServerService btcPay, ApplicationDbContext db, DateTime? createdSinceUtc, ILogger logger, CancellationToken ct)
        {
            int closed = 0;

            // null = the main (sponsorship) store.
            var stores = new List<string?> { null };
            if (!string.IsNullOrWhiteSpace(btcPay.ReviewDonationsStoreId))
            {
                stores.Add(btcPay.ReviewDonationsStoreId);
            }

            foreach (var storeId in stores)
            {
                foreach (var invoice in await btcPay.GetExpiredInvoicesWithPaymentsAsync(storeId, createdSinceUtc).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (!await IsRecordedPaidAsync(db, invoice.Id, ct).ConfigureAwait(false)
                            || !await IsConfirmedAsync(btcPay, storeId, invoice.Id).ConfigureAwait(false))
                        {
                            continue;
                        }

                        if (!await btcPay.MarkInvoiceSettledAsync(storeId, invoice.Id).ConfigureAwait(false))
                        {
                            return new Result(closed, true);
                        }

                        closed++;
                        logger.LogInformation("BTCPay invoice {InvoiceId} was paid but shown as expired; marked settled.", invoice.Id);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Could not mark paid BTCPay invoice {InvoiceId} as settled.", invoice.Id);
                    }
                }
            }

            return new Result(closed, false);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            bool all = true;
            try
            {
                await Task.Delay(StartDelay, stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    var wait = Interval;
                    try
                    {
                        using var scope = this.scopes.CreateScope();
                        var result = await CloseAsync(
                            scope.ServiceProvider.GetRequiredService<IBtcPayServerService>(),
                            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
                            all ? null : DateTime.UtcNow - RecentWindow,
                            this.logger,
                            stoppingToken);

                        if (result.Refused)
                        {
                            wait = RefusedInterval;
                            this.logger.LogWarning(
                                "BTCPay refused to mark paid invoices as settled: the API key needs the btcpay.store.canmanageinvoicestatus permission.");
                        }
                        else
                        {
                            all = false;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        this.logger.LogWarning(ex, "Closing paid BTCPay invoices failed; will retry.");
                    }

                    await Task.Delay(wait, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // shutting down
            }
        }

        private static async Task<bool> IsRecordedPaidAsync(ApplicationDbContext db, string invoiceId, CancellationToken ct) =>
            await db.SponsoredListingInvoices.AnyAsync(
                i => i.ProcessorInvoiceId == invoiceId && (i.PaymentStatus == PaymentStatus.Paid || i.PaymentStatus == PaymentStatus.OverPayment), ct).ConfigureAwait(false)
            || await db.Submissions.AnyAsync(s => s.BtcPayInvoiceId == invoiceId && s.PaidUtc != null, ct).ConfigureAwait(false)
            || await db.VerificationRequests.AnyAsync(v => v.BtcPayInvoiceId == invoiceId && v.PaidUtc != null, ct).ConfigureAwait(false)
            || await db.ProblemReports.AnyAsync(p => p.BtcPayInvoiceId == invoiceId && p.PaidUtc != null, ct).ConfigureAwait(false);

        private static async Task<bool> IsConfirmedAsync(IBtcPayServerService btcPay, string? storeId, string invoiceId)
        {
            var method = storeId == null
                ? await btcPay.GetXmrPaymentMethodAsync(invoiceId).ConfigureAwait(false)
                : await btcPay.GetXmrPaymentMethodOnStoreAsync(storeId, invoiceId).ConfigureAwait(false);
            return method?.Payments is { Count: > 0 } payments
                && payments.All(p => string.Equals(p.Status, "Settled", StringComparison.OrdinalIgnoreCase));
        }

        public readonly record struct Result(int Closed, bool Refused);
    }
}
