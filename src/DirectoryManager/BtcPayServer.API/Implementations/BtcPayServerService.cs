using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using BtcPayServer.API.Constants;
using BtcPayServer.API.Interfaces;
using BtcPayServer.API.Models;
using DirectoryManager.Common.Interfaces;
using DirectoryManager.Common.Models;
using Newtonsoft.Json;

namespace BtcPayServer.API.Implementations
{
    public class BtcPayServerService : IBtcPayServerService, IRateConversionService
    {
        private readonly string storeId;
        private readonly string webhookSecret;
        private readonly HttpClient client;

        public string DefaultCurrency { get; }
        public string SuccessUrl { get; }
        public string CancelUrl { get; }
        public string ReviewDonationsStoreId { get; }

        public string BaseUrl { get; }

        public BtcPayServerService(BtcPayServerConfigs configs)
        {
            ArgumentNullException.ThrowIfNull(configs);

            if (string.IsNullOrWhiteSpace(configs.BaseUrl))
                throw new ArgumentNullException(nameof(configs.BaseUrl));
            if (string.IsNullOrWhiteSpace(configs.ApiKey))
                throw new ArgumentNullException(nameof(configs.ApiKey));
            if (string.IsNullOrWhiteSpace(configs.StoreId))
                throw new ArgumentNullException(nameof(configs.StoreId));
            if (string.IsNullOrWhiteSpace(configs.WebhookSecret))
                throw new ArgumentNullException(nameof(configs.WebhookSecret));

            this.storeId = configs.StoreId.Trim();
            this.webhookSecret = configs.WebhookSecret.Trim();
            this.DefaultCurrency = configs.DefaultCurrency;
            this.SuccessUrl = configs.SuccessUrl;
            this.CancelUrl = configs.CancelUrl;
            this.ReviewDonationsStoreId = configs.ReviewDonationsStoreId?.Trim() ?? string.Empty;
            this.BaseUrl = configs.BaseUrl.TrimEnd('/');

            this.client = new HttpClient
            {
                BaseAddress = new Uri(configs.BaseUrl.TrimEnd('/') + "/"),
            };

            this.client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("token", configs.ApiKey.Trim());

            this.client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue(
                    StringConstants.JsonMediaType));
        }

        public async Task<BtcPayInvoiceResponse> CreateInvoiceAsync(
            BtcPayInvoiceRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var url = $"api/v1/stores/{this.storeId}/invoices";
            var json = JsonConvert.SerializeObject(request);
            var content = new StringContent(
                json,
                Encoding.UTF8,
                StringConstants.JsonMediaType);

            var response = await this.client.PostAsync(url, content)
                .ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync()
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay invoice creation failed " +
                    $"({(int)response.StatusCode}): {body}");
            }

            return JsonConvert.DeserializeObject<BtcPayInvoiceResponse>(body)
                ?? throw new InvalidOperationException(
                    "Failed to deserialize BTCPay invoice response.");
        }

        public Task<BtcPayInvoiceResponse> CreateInvoiceOnStoreAsync(
            string storeId, BtcPayInvoiceRequest request)
        {
            if (string.IsNullOrWhiteSpace(storeId))
                throw new ArgumentNullException(nameof(storeId));
            ArgumentNullException.ThrowIfNull(request);
            return this.PostInvoiceAsync(storeId.Trim(), request);
        }

        public async Task<BtcPayInvoiceResponse> GetInvoiceOnStoreAsync(
            string storeId, string invoiceId)
        {
            if (string.IsNullOrWhiteSpace(storeId))
                throw new ArgumentNullException(nameof(storeId));
            if (string.IsNullOrWhiteSpace(invoiceId))
                throw new ArgumentNullException(nameof(invoiceId));

            var url = $"api/v1/stores/{storeId.Trim()}/invoices/{SafeId(invoiceId)}";
            var response = await this.client.GetAsync(url).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay get invoice failed ({(int)response.StatusCode}): {body}");
            }

            return JsonConvert.DeserializeObject<BtcPayInvoiceResponse>(body)
                ?? throw new InvalidOperationException(
                    "Failed to deserialize BTCPay invoice response.");
        }

        public async Task<BtcPayPaymentMethod?> GetXmrPaymentMethodOnStoreAsync(
            string storeId, string invoiceId)
        {
            if (string.IsNullOrWhiteSpace(storeId))
                throw new ArgumentNullException(nameof(storeId));
            if (string.IsNullOrWhiteSpace(invoiceId))
                throw new ArgumentNullException(nameof(invoiceId));

            var url = $"api/v1/stores/{storeId.Trim()}/invoices/{SafeId(invoiceId)}/payment-methods";
            var response = await this.client.GetAsync(url).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay get invoice payment methods failed ({(int)response.StatusCode}): {body}");
            }

            var methods = JsonConvert.DeserializeObject<List<BtcPayPaymentMethod>>(body)
                ?? new List<BtcPayPaymentMethod>();

            return methods.FirstOrDefault(IsXmrPaymentMethod);
        }

        private async Task<BtcPayInvoiceResponse> PostInvoiceAsync(
            string targetStoreId, BtcPayInvoiceRequest request)
        {
            var url = $"api/v1/stores/{targetStoreId}/invoices";
            var json = JsonConvert.SerializeObject(request);
            var content = new StringContent(json, Encoding.UTF8, StringConstants.JsonMediaType);

            var response = await this.client.PostAsync(url, content).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay invoice creation failed ({(int)response.StatusCode}): {body}");
            }

            return JsonConvert.DeserializeObject<BtcPayInvoiceResponse>(body)
                ?? throw new InvalidOperationException(
                    "Failed to deserialize BTCPay invoice response.");
        }

        public async Task<BtcPayInvoiceResponse> GetInvoiceAsync(string invoiceId)
        {
            if (string.IsNullOrWhiteSpace(invoiceId))
                throw new ArgumentNullException(nameof(invoiceId));

            var url = $"api/v1/stores/{this.storeId}/invoices/{SafeId(invoiceId)}";
            var response = await this.client.GetAsync(url).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync()
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay get invoice failed " +
                    $"({(int)response.StatusCode}): {body}");
            }

            return JsonConvert.DeserializeObject<BtcPayInvoiceResponse>(body)
                ?? throw new InvalidOperationException(
                    "Failed to deserialize BTCPay invoice response.");
        }

        public async Task<BtcPayPaymentMethod?> GetXmrPaymentMethodAsync(
            string invoiceId)
        {
            if (string.IsNullOrWhiteSpace(invoiceId))
                throw new ArgumentNullException(nameof(invoiceId));

            var url =
                $"api/v1/stores/{this.storeId}/invoices/{SafeId(invoiceId)}/payment-methods";

            var response = await this.client.GetAsync(url).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync()
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay get invoice payment methods failed " +
                    $"({(int)response.StatusCode}): {body}");
            }

            var methods = JsonConvert.DeserializeObject<List<BtcPayPaymentMethod>>(
                body) ?? new List<BtcPayPaymentMethod>();

            return methods.FirstOrDefault(IsXmrPaymentMethod);
        }

        public async Task<List<BtcPayInvoiceResponse>> GetExpiredInvoicesWithPaymentsAsync(string? storeId, DateTime? createdSinceUtc)
        {
            const int pageSize = 100;
            const int maxPages = 100;
            var target = string.IsNullOrWhiteSpace(storeId) ? this.storeId : storeId.Trim();
            var since = createdSinceUtc is DateTime s
                ? $"&startDate={new DateTimeOffset(DateTime.SpecifyKind(s, DateTimeKind.Utc)).ToUnixTimeSeconds()}"
                : string.Empty;
            var found = new List<BtcPayInvoiceResponse>();

            for (int page = 0; page < maxPages; page++)
            {
                var url = $"api/v1/stores/{target}/invoices?status=Expired&take={pageSize}&skip={page * pageSize}{since}";
                using var response = await this.client.GetAsync(url).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"BTCPay list invoices failed ({(int)response.StatusCode}): {body}");
                }

                var batch = JsonConvert.DeserializeObject<List<BtcPayInvoiceResponse>>(body) ?? new List<BtcPayInvoiceResponse>();
                found.AddRange(batch.Where(i => i.Status == "Expired" && (i.AdditionalStatus is "PaidLate" or "PaidPartial")));
                if (batch.Count < pageSize)
                {
                    break;
                }
            }

            return found;
        }

        public async Task<bool> MarkInvoiceSettledAsync(string? storeId, string invoiceId)
        {
            if (string.IsNullOrEmpty(invoiceId) || invoiceId.Length > 64 || !invoiceId.All(char.IsAsciiLetterOrDigit))
            {
                throw new ArgumentException("Invalid BTCPay invoice id.", nameof(invoiceId));
            }

            var target = string.IsNullOrWhiteSpace(storeId) ? this.storeId : storeId.Trim();
            using var content = new StringContent("{\"status\":\"Settled\"}", Encoding.UTF8, StringConstants.JsonMediaType);
            using var response = await this.client
                .PostAsync($"api/v1/stores/{target}/invoices/{invoiceId}/status", content).ConfigureAwait(false);
            if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
            {
                return false;
            }

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                throw new InvalidOperationException($"BTCPay mark settled failed ({(int)response.StatusCode}): {body}");
            }

            return true;
        }

        public async Task<BtcPayStoreRateResponse?> GetStoreRateAsync(
            string baseCurrency,
            string quoteCurrency)
        {
            if (string.IsNullOrWhiteSpace(baseCurrency))
                throw new ArgumentNullException(nameof(baseCurrency));
            if (string.IsNullOrWhiteSpace(quoteCurrency))
                throw new ArgumentNullException(nameof(quoteCurrency));

            baseCurrency = baseCurrency.Trim().ToUpperInvariant();
            quoteCurrency = quoteCurrency.Trim().ToUpperInvariant();

            var pair = $"{baseCurrency}_{quoteCurrency}";
            var url =
                $"api/v1/stores/{this.storeId}/rates" +
                $"?currencyPair={Uri.EscapeDataString(pair)}";

            var response = await this.client.GetAsync(url).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync()
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"BTCPay store rate lookup failed for {pair} " +
                    $"({(int)response.StatusCode}): {body}");
            }

            var rates = JsonConvert.DeserializeObject<List<BtcPayStoreRateResponse>>(
                body) ?? new List<BtcPayStoreRateResponse>();

            return rates.FirstOrDefault(r =>
                string.Equals(
                    r.CurrencyPair,
                    pair,
                    StringComparison.OrdinalIgnoreCase));
        }

        public async Task<decimal> GetXmrRateAsync(string quoteCurrency = "USD")
        {
            var rate = await this.GetStoreRateAsync("XMR", quoteCurrency)
                .ConfigureAwait(false);

            if (rate is null)
            {
                throw new InvalidOperationException(
                    $"No XMR rate found for quote currency '{quoteCurrency}'.");
            }

            if (rate.Errors is not null && rate.Errors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"BTCPay returned rate errors for {rate.CurrencyPair}: " +
                    string.Join(", ", rate.Errors));
            }

            return rate.Rate;
        }

        public async Task<ConversionEstimate> GetEstimatedConversionAsync(
            decimal amount,
            string fromCurrency,
            string toCurrency)
        {
            if (string.IsNullOrWhiteSpace(fromCurrency))
                throw new ArgumentNullException(nameof(fromCurrency));
            if (string.IsNullOrWhiteSpace(toCurrency))
                throw new ArgumentNullException(nameof(toCurrency));

            fromCurrency = fromCurrency.Trim().ToUpperInvariant();
            toCurrency = toCurrency.Trim().ToUpperInvariant();

            if (string.Equals(fromCurrency, toCurrency, StringComparison.Ordinal))
            {
                return new ConversionEstimate
                {
                    EstimatedAmount = amount,
                    FromCurrency = fromCurrency,
                    ToCurrency = toCurrency,
                };
            }

            // Try the direct pair first (e.g. XMR_USD when converting XMR -> USD).
            var direct = await this.TryGetRateAsync(fromCurrency, toCurrency)
                .ConfigureAwait(false);

            if (direct.HasValue)
            {
                return new ConversionEstimate
                {
                    EstimatedAmount = amount * direct.Value,
                    FromCurrency = fromCurrency,
                    ToCurrency = toCurrency,
                };
            }

            // Fall back to the inverse pair (e.g. XMR_USD when converting USD -> XMR).
            var inverse = await this.TryGetRateAsync(toCurrency, fromCurrency)
                .ConfigureAwait(false);

            if (inverse.HasValue && inverse.Value > 0m)
            {
                return new ConversionEstimate
                {
                    EstimatedAmount = amount / inverse.Value,
                    FromCurrency = fromCurrency,
                    ToCurrency = toCurrency,
                };
            }

            throw new InvalidOperationException(
                $"BTCPay could not resolve a rate for " +
                $"{fromCurrency}->{toCurrency} (tried both directions).");
        }

        /// <summary>An invoice id goes into the API path, so it may only be what BTCPay issues: letters and digits.</summary>
        private static string SafeId(string invoiceId)
        {
            var id = (invoiceId ?? string.Empty).Trim();
            if (id.Length == 0 || id.Length > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c)))
            {
                throw new ArgumentException("Invalid BTCPay invoice id.", nameof(invoiceId));
            }

            return id;
        }

        public bool IsWebhookValid(
            string requestBody,
            string btcPaySigHeader,
            out string errorMsg)
        {
            errorMsg = "Unknown error";

            if (string.IsNullOrWhiteSpace(btcPaySigHeader))
            {
                errorMsg = "Missing BTCPay-Sig header.";
                return false;
            }

            // Never verify against an empty secret: anyone can compute that signature.
            if (string.IsNullOrEmpty(this.webhookSecret))
            {
                errorMsg = "Webhook secret is not configured.";
                return false;
            }

            if (!btcPaySigHeader.StartsWith(
                    StringConstants.SigPrefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                errorMsg = "BTCPay-Sig header has unexpected format.";
                return false;
            }

            var receivedHex = btcPaySigHeader[StringConstants.SigPrefix.Length..];

            if (string.IsNullOrWhiteSpace(requestBody))
            {
                errorMsg = "Empty request body.";
                return false;
            }

            var computed = ComputeHmacSha256(requestBody, this.webhookSecret);

            if (FixedTimeHexEquals(computed, receivedHex))
            {
                errorMsg = string.Empty;
                return true;
            }

            errorMsg = "HMAC signature does not match.";
            return false;
        }

        /// <summary>
        /// Constant-time comparison of two hex strings, case-insensitive.
        /// Returns false (without leaking timing info) on length mismatch or invalid hex.
        /// </summary>
        private static bool FixedTimeHexEquals(string a, string b)
        {
            if (a is null || b is null || a.Length != b.Length || (a.Length % 2) != 0)
            {
                return false;
            }

            try
            {
                var aBytes = Convert.FromHexString(a);
                var bBytes = Convert.FromHexString(b);
                return CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private async Task<decimal?> TryGetRateAsync(
            string baseCurrency,
            string quoteCurrency)
        {
            try
            {
                var rate = await this.GetStoreRateAsync(baseCurrency, quoteCurrency)
                    .ConfigureAwait(false);

                if (rate is null)
                    return null;
                if (rate.Errors is not null && rate.Errors.Count > 0)
                    return null;
                if (rate.Rate <= 0m)
                    return null;

                return rate.Rate;
            }
            catch
            {
                return null;
            }
        }

        private static string ComputeHmacSha256(string data, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
            return BitConverter.ToString(hash)
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static bool IsXmrPaymentMethod(BtcPayPaymentMethod method)
        {
            if (method is null)
                return false;

            if (string.Equals(
                    method.CryptoCode,
                    "XMR",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(method.PaymentMethodId) &&
                method.PaymentMethodId.StartsWith(
                    "XMR",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }
    }
}