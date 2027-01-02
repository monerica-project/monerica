using BtcPayServer.API.Models;

namespace BtcPayServer.API.Interfaces
{
    public interface IBtcPayServerService
    {
        string DefaultCurrency { get; }
        string SuccessUrl { get; }
        string CancelUrl { get; }
        string ReviewDonationsStoreId { get; }

        // Base URL of the BTCPay instance (e.g. https://btcpayserver.monerica.com), from config.
        string BaseUrl { get; }

        Task<BtcPayInvoiceResponse> CreateInvoiceAsync(BtcPayInvoiceRequest request);
        Task<BtcPayInvoiceResponse> GetInvoiceAsync(string invoiceId);

        // Same server + (account-level) API key, but targeting an arbitrary store — used
        // for the separate "Monerica - ReviewRequests" donation store.
        Task<BtcPayInvoiceResponse> CreateInvoiceOnStoreAsync(string storeId, BtcPayInvoiceRequest request);
        Task<BtcPayInvoiceResponse> GetInvoiceOnStoreAsync(string storeId, string invoiceId);
        Task<BtcPayPaymentMethod?> GetXmrPaymentMethodOnStoreAsync(string storeId, string invoiceId);
        Task<BtcPayPaymentMethod?> GetXmrPaymentMethodAsync(string invoiceId);

        /// <summary>
        /// Expired invoices that did receive money ("PaidLate" or "PaidPartial"), newest first.
        /// A null <paramref name="storeId"/> means the main (sponsorship) store.
        /// </summary>
        Task<List<BtcPayInvoiceResponse>> GetExpiredInvoicesWithPaymentsAsync(string? storeId, DateTime? createdSinceUtc);

        /// <summary>
        /// Marks an expired invoice as settled in BTCPay (same as "Mark as settled" on its invoice page).
        /// False when BTCPay refuses because the API key lacks "btcpay.store.canmanageinvoicestatus".
        /// </summary>
        Task<bool> MarkInvoiceSettledAsync(string? storeId, string invoiceId);

        Task<BtcPayStoreRateResponse?> GetStoreRateAsync(
            string baseCurrency,
            string quoteCurrency);

        Task<decimal> GetXmrRateAsync(string quoteCurrency = "USD");

        bool IsWebhookValid(
            string requestBody,
            string btcPaySigHeader,
            out string errorMsg);
    }
}