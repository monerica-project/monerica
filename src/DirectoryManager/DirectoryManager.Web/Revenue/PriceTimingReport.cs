using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;

namespace DirectoryManager.Web.Revenue
{
    /// <summary>
    /// Relates each paid invoice to the coin's price: the rate it was paid at against the daily price
    /// around it, the coins received, any discount, and what the coins are worth now.
    /// </summary>
    public static class PriceTimingReport
    {
        /// <summary>Days of price history looked at before each payment.</summary>
        public const int LookbackDays = 30;

        /// <summary>Fewest daily prices in the lookback for the average to count.</summary>
        public const int MinLookbackPoints = 10;

        /// <param name="invoices">Any invoices; only paid ones in the window, priced in USD and paid in <paramref name="coin"/>, are used.</param>
        /// <param name="dailyPrices">USD price per UTC day (keys at midnight); should start <see cref="LookbackDays"/> before the window.</param>
        /// <returns>Rows newest first, with the summary figures.</returns>
        public static PriceTimingResult Build(
            IEnumerable<SponsoredListingInvoice> invoices,
            IReadOnlyDictionary<DateTime, decimal> dailyPrices,
            decimal? currentRate,
            DateTime startUtc,
            DateTime endUtc,
            Currency coin)
        {
            var result = new PriceTimingResult { CurrentRate = currentRate is > 0m ? currentRate : null };

            result.Prices = dailyPrices
                .Where(p => p.Key >= startUtc.Date && p.Key <= endUtc.Date && p.Value > 0m)
                .OrderBy(p => p.Key)
                .Select(p => (p.Key, p.Value))
                .ToList();

            foreach (var inv in invoices
                .Where(i => i.PaymentStatus == PaymentStatus.Paid
                    && i.CreateDate >= startUtc && i.CreateDate <= endUtc
                    && i.Currency == Currency.USD && i.PaidInCurrency == coin)
                .OrderByDescending(i => i.CreateDate))
            {
                var received = inv.OutcomeAmount > 0m ? inv.OutcomeAmount : inv.PaidAmount;
                decimal? rate = inv.PaymentRate > 0m ? inv.PaymentRate
                    : inv.PaidAmount > 0m ? inv.Amount / inv.PaidAmount
                    : null;

                var list = inv.OriginalAmount is > 0m && inv.OriginalAmount.Value > inv.Amount ? inv.OriginalAmount.Value : inv.Amount;
                var discountUsd = list - inv.Amount;

                var row = new PriceTimingRow
                {
                    SponsoredListingInvoiceId = inv.SponsoredListingInvoiceId,
                    PaidUtc = inv.CreateDate,
                    ListingName = inv.DirectoryEntry?.Name ?? string.Empty,
                    SponsorshipType = inv.SponsorshipType,
                    ListPriceUsd = list,
                    DiscountUsd = discountUsd,
                    DiscountPercent = list > 0m ? discountUsd / list * 100m : 0m,
                    UsdPaid = inv.Amount,
                    RateWhenPaid = rate,
                    CoinReceived = received,
                    DiscountInCoin = discountUsd > 0m && rate is > 0m ? discountUsd / rate.Value : null,
                    UsdNow = result.CurrentRate.HasValue && received > 0m ? received * result.CurrentRate.Value : null,
                };

                if (rate is > 0m)
                {
                    var window = new List<decimal>();
                    for (int d = 1; d <= LookbackDays; d++)
                    {
                        if (dailyPrices.TryGetValue(inv.CreateDate.Date.AddDays(-d), out var p) && p > 0m)
                        {
                            window.Add(p);
                        }
                    }

                    if (window.Count >= MinLookbackPoints)
                    {
                        var avg = window.Average();
                        row.Average30 = avg;
                        row.VsAverage30Percent = (rate.Value - avg) / avg * 100m;

                        var low = Math.Min(window.Min(), rate.Value);
                        var high = Math.Max(window.Max(), rate.Value);
                        row.RangePosition = high > low ? (rate.Value - low) / (high - low) * 100m : 50m;
                    }
                }

                result.Rows.Add(row);
            }

            var rows = result.Rows;
            result.TotalUsd = rows.Sum(r => r.UsdPaid);
            result.TotalCoin = rows.Sum(r => r.CoinReceived);
            result.TotalListPriceUsd = rows.Sum(r => r.ListPriceUsd);
            result.TotalDiscountUsd = rows.Sum(r => r.DiscountUsd);
            result.DiscountedCount = rows.Count(r => r.DiscountUsd > 0m);

            // Average rate paid: weight each payment's rate by the dollars paid at it (harmonic mean),
            // so processor fees taken out of the coins received don't distort it.
            var rated = rows.Where(r => r.RateWhenPaid is > 0m && r.UsdPaid > 0m).ToList();
            var coinsAtRate = rated.Sum(r => r.UsdPaid / r.RateWhenPaid!.Value);
            result.AverageRatePaid = coinsAtRate > 0m ? rated.Sum(r => r.UsdPaid) / coinsAtRate : null;

            result.AverageMarketPrice = result.Prices.Count > 0 ? result.Prices.Average(p => p.Usd) : null;
            if (result.AverageRatePaid.HasValue && result.AverageMarketPrice is > 0m)
            {
                result.RatePaidVsMarketPercent =
                    (result.AverageRatePaid.Value - result.AverageMarketPrice.Value) / result.AverageMarketPrice.Value * 100m;
            }

            var timed = rows.Where(r => r.VsAverage30Percent.HasValue).ToList();
            result.PaidAboveAverageCount = timed.Count(r => r.VsAverage30Percent > 0m);
            result.PaidBelowAverageCount = timed.Count(r => r.VsAverage30Percent <= 0m);
            result.UsdPaidAboveAverage = timed.Where(r => r.VsAverage30Percent > 0m).Sum(r => r.UsdPaid);
            result.UsdPaidBelowAverage = timed.Where(r => r.VsAverage30Percent <= 0m).Sum(r => r.UsdPaid);
            result.WeightedVsAverage30Percent = Weighted(timed);
            result.DiscountedVsAverage30Percent = Weighted(timed.Where(r => r.DiscountUsd > 0m).ToList());
            result.FullPriceVsAverage30Percent = Weighted(timed.Where(r => r.DiscountUsd <= 0m).ToList());

            var valued = rows.Where(r => r.UsdNow.HasValue).ToList();
            result.TotalUsdNow = valued.Count > 0 ? valued.Sum(r => r.UsdNow!.Value) : null;

            return result;
        }

        private static decimal? Weighted(IReadOnlyCollection<PriceTimingRow> rows)
        {
            var usd = rows.Sum(r => r.UsdPaid);
            return usd > 0m ? rows.Sum(r => r.VsAverage30Percent!.Value * r.UsdPaid) / usd : null;
        }
    }
}
