using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Web.Revenue;

namespace DirectoryManager.Web.Tests.Revenue
{
    public class PriceTimingReportTests
    {
        private const Currency Coin = Currency.XMR;
        private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime End = new(2026, 3, 31, 23, 59, 59, DateTimeKind.Utc);

        private static SponsoredListingInvoice Paid(int id, DateTime when, decimal usd, decimal rate, decimal? original = null) =>
            new()
            {
                SponsoredListingInvoiceId = id,
                CreateDate = when,
                PaymentStatus = PaymentStatus.Paid,
                Currency = Currency.USD,
                Amount = usd,
                OriginalAmount = original,
                PaidInCurrency = Coin,
                PaidAmount = usd / rate,
                OutcomeAmount = usd / rate,
                PaymentRate = rate,
            };

        // A flat price of 100 from Dec 1 through Mar 31.
        private static Dictionary<DateTime, decimal> FlatPrices(decimal price = 100m)
        {
            var d = new Dictionary<DateTime, decimal>();
            for (var day = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc); day <= End.Date; day = day.AddDays(1))
            {
                d[day] = price;
            }

            return d;
        }

        [Fact]
        public void PaymentAboveThe30DayAverage_IsMeasuredInPercent()
        {
            var inv = Paid(1, new DateTime(2026, 2, 10, 12, 0, 0, DateTimeKind.Utc), 240m, 120m);

            var r = PriceTimingReport.Build(new[] { inv }, FlatPrices(), 150m, Start, End, Coin);

            var row = Assert.Single(r.Rows);
            Assert.Equal(100m, row.Average30);
            Assert.Equal(20m, row.VsAverage30Percent);
            Assert.Equal(100m, row.RangePosition); // above the whole 30-day range
            Assert.Equal(2m, row.CoinReceived);
            Assert.Equal(300m, row.UsdNow);
            Assert.Equal(60m, row.ChangeUsd);
            Assert.Equal(1, r.PaidAboveAverageCount);
            Assert.Equal(0, r.PaidBelowAverageCount);
            Assert.Equal(20m, r.WeightedVsAverage30Percent);
        }

        [Fact]
        public void Discount_ComesFromTheOriginalAmount()
        {
            var inv = Paid(1, new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc), 80m, 100m, original: 100m);

            var r = PriceTimingReport.Build(new[] { inv }, FlatPrices(), null, Start, End, Coin);

            var row = Assert.Single(r.Rows);
            Assert.Equal(100m, row.ListPriceUsd);
            Assert.Equal(20m, row.DiscountUsd);
            Assert.Equal(20m, row.DiscountPercent);
            Assert.Equal(0.2m, row.DiscountInCoin);
            Assert.Null(row.UsdNow);
            Assert.Equal(1, r.DiscountedCount);
            Assert.Equal(20m, r.TotalDiscountUsd);
            Assert.Equal(100m, r.TotalListPriceUsd);
        }

        [Fact]
        public void AverageRatePaid_IsWeightedByDollars()
        {
            var invoices = new[]
            {
                Paid(1, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 100m, 100m), // 1 coin
                Paid(2, new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc), 300m, 150m), // 2 coins
            };

            var r = PriceTimingReport.Build(invoices, FlatPrices(), null, Start, End, Coin);

            Assert.Equal(400m, r.TotalUsd);
            Assert.Equal(3m, r.TotalCoin);
            Assert.Equal(Math.Round(400m / 3m, 6), Math.Round(r.AverageRatePaid!.Value, 6));
            Assert.Equal(100m, r.AverageMarketPrice);
            Assert.Equal(2, r.Rows[0].SponsoredListingInvoiceId); // newest first
        }

        [Fact]
        public void UnpaidOutOfWindowAndOtherCoinInvoices_AreLeftOut()
        {
            var unpaid = Paid(1, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 100m, 100m);
            unpaid.PaymentStatus = PaymentStatus.Expired;
            var early = Paid(2, new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc), 100m, 100m);
            var otherCoin = Paid(3, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 100m, 100m);
            otherCoin.PaidInCurrency = Currency.Unknown;

            var r = PriceTimingReport.Build(new[] { unpaid, early, otherCoin }, FlatPrices(), 100m, Start, End, Coin);

            Assert.Empty(r.Rows);
            Assert.Null(r.AverageRatePaid);
            Assert.Null(r.TotalUsdNow);
        }

        [Fact]
        public void TooLittlePriceHistory_LeavesTheTimingEmpty()
        {
            var inv = Paid(1, new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc), 100m, 100m);
            var fewDays = new Dictionary<DateTime, decimal> { [new DateTime(2026, 2, 9, 0, 0, 0, DateTimeKind.Utc)] = 90m };

            var r = PriceTimingReport.Build(new[] { inv }, fewDays, null, Start, End, Coin);

            var row = Assert.Single(r.Rows);
            Assert.Null(row.Average30);
            Assert.Null(row.VsAverage30Percent);
            Assert.Null(r.WeightedVsAverage30Percent);
        }
    }
}
