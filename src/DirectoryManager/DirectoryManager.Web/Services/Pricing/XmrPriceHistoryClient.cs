using System.Globalization;
using System.Text.Json;

namespace DirectoryManager.Web.Services.Pricing
{
    /// <summary>
    /// XMR/USD prices from MoneroMarketCap's public API (no key): daily history
    /// (<c>/api/price/xmr/daily?from=&amp;to=</c>, stored daily closes since 2024-08-24) and the current
    /// price (<c>/api/price/xmr</c>). Config key <c>MoneroMarketCap:PriceApiBaseUrl</c>.
    /// </summary>
    public class XmrPriceHistoryClient
    {
        private readonly HttpClient http;
        private readonly ILogger<XmrPriceHistoryClient> logger;

        public XmrPriceHistoryClient(HttpClient http, IConfiguration config, ILogger<XmrPriceHistoryClient> logger)
        {
            this.http = http;
            this.logger = logger;
            var baseUrl = config["MoneroMarketCap:PriceApiBaseUrl"];
            this.http.BaseAddress = new Uri((string.IsNullOrWhiteSpace(baseUrl) ? "https://moneromarketcap.com" : baseUrl).TrimEnd('/') + "/");
        }

        /// <returns>USD price per UTC day in [fromDay, toDay]; empty when the API can't be reached.</returns>
        public async Task<Dictionary<DateTime, decimal>> GetDailyAsync(DateTime fromDay, DateTime toDay, CancellationToken ct = default)
        {
            var result = new Dictionary<DateTime, decimal>();
            var inv = CultureInfo.InvariantCulture;

            // The API allows 4000 days per request.
            for (var start = fromDay.Date; start <= toDay.Date; start = start.AddDays(3650))
            {
                var end = start.AddDays(3649) < toDay.Date ? start.AddDays(3649) : toDay.Date;
                try
                {
                    var url = $"api/price/xmr/daily?from={start.ToString("yyyy-MM-dd", inv)}&to={end.ToString("yyyy-MM-dd", inv)}";
                    using var doc = JsonDocument.Parse(await this.http.GetStringAsync(url, ct));
                    foreach (var p in doc.RootElement.GetProperty("prices").EnumerateArray())
                    {
                        if (DateTime.TryParseExact(p.GetProperty("date").GetString(), "yyyy-MM-dd", inv, DateTimeStyles.None, out var d)
                            && p.GetProperty("usd").TryGetDecimal(out var usd) && usd > 0)
                        {
                            result[DateTime.SpecifyKind(d, DateTimeKind.Utc)] = usd;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
                {
                    this.logger.LogWarning(ex, "XMR daily price history request failed");
                }
            }

            return result;
        }

        /// <returns>Current XMR/USD price, or null when the API can't be reached.</returns>
        public async Task<decimal?> GetCurrentAsync(CancellationToken ct = default)
        {
            try
            {
                using var doc = JsonDocument.Parse(await this.http.GetStringAsync("api/price/xmr", ct));
                return doc.RootElement.GetProperty("priceUsd").TryGetDecimal(out var p) && p > 0 ? p : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
            {
                this.logger.LogWarning(ex, "XMR current price request failed");
                return null;
            }
        }
    }
}
