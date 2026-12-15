using DirectoryManager.Web.Revenue;

namespace DirectoryManager.Web.Tests.Revenue
{
    public class SellHoldAdviceTests
    {
        private static readonly DateTime Today = new (2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void No_current_price_gives_no_reading()
        {
            Assert.Null(SellHoldAdvice.Build(null, 100m, Flat(200, 100m), Today));
        }

        [Fact]
        public void Too_little_history_gives_no_reading()
        {
            Assert.Null(SellHoldAdvice.Build(100m, 100m, Flat(SellHoldAdvice.MinHistoryPoints - 1, 100m), Today));
        }

        [Fact]
        public void Price_near_the_year_high_reads_sell()
        {
            var r = SellHoldAdvice.Build(190m, 100m, Ramp(100m, 200m), Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.True(r.RangePosition >= 70m);
        }

        [Fact]
        public void Price_near_the_year_low_reads_hold()
        {
            var r = SellHoldAdvice.Build(105m, 150m, Ramp(200m, 100m), Today)!;
            Assert.Equal(SellHoldVerdict.Hold, r.Verdict);
            Assert.Equal(150m, r.RateWhenPaid);
        }

        [Fact]
        public void Price_in_the_middle_reads_sell_part()
        {
            // Flat at 150 with one old low and one old high: the middle of the range, on its average.
            var prices = Flat(200, 150m);
            prices[Today.AddDays(-150)] = 100m;
            prices[Today.AddDays(-140)] = 200m;
            var r = SellHoldAdvice.Build(150m, 150m, prices, Today)!;
            Assert.Equal(SellHoldVerdict.SellPart, r.Verdict);
            Assert.True(r.HoldAtOrBelow < 150m && r.SellAtOrAbove > 150m);
        }

        [Fact]
        public void A_jump_over_the_ninety_day_average_reads_sell_even_mid_range()
        {
            // Year high 300 long ago, then 100 for months; 120 is 20% over the average but low in the range.
            var prices = Flat(200, 100m);
            prices[Today.AddDays(-190)] = 300m;
            var r = SellHoldAdvice.Build(120m, 100m, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.Equal(115m, r.SellAtOrAbove);
        }

        [Fact]
        public void Trigger_prices_match_the_verdict_tests()
        {
            var prices = Ramp(100m, 200m);
            var mid = SellHoldAdvice.Build(150m, null, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, SellHoldAdvice.Build(mid.SellAtOrAbove, null, prices, Today)!.Verdict);
            Assert.Null(mid.RateWhenPaid);
        }

        private static Dictionary<DateTime, decimal> Flat(int days, decimal price)
        {
            var d = new Dictionary<DateTime, decimal>();
            for (int i = 1; i <= days; i++)
            {
                d[Today.AddDays(-i)] = price;
            }

            return d;
        }

        private static Dictionary<DateTime, decimal> Ramp(decimal from, decimal to)
        {
            var d = new Dictionary<DateTime, decimal>();
            const int days = 300;
            for (int i = 0; i < days; i++)
            {
                d[Today.AddDays(-(days - i))] = from + ((to - from) * i / (days - 1));
            }

            return d;
        }
    }
}
