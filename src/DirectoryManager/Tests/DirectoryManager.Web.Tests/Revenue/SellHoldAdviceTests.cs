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
        public void A_deep_dip_below_the_paid_rate_and_low_against_history_reads_hold()
        {
            var r = SellHoldAdvice.Build(105m, 150m, Ramp(200m, 100m), Today)!;
            Assert.Equal(SellHoldVerdict.Hold, r.Verdict);
            Assert.Equal(SellHoldReason.HoldDeepDip, r.Reason);
            Assert.Equal(150m, r.RateWhenPaid);
            Assert.True(r.VsPaidPercent <= -15m);
        }

        [Fact]
        public void A_low_price_that_is_not_a_loss_on_this_payment_reads_sell()
        {
            // Same low market as above, but these coins came in at 105: nothing to wait for.
            var r = SellHoldAdvice.Build(105m, 105m, Ramp(200m, 100m), Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.Equal(SellHoldReason.SellDefault, r.Reason);
        }

        [Fact]
        public void A_small_dip_below_the_paid_rate_reads_sell()
        {
            // 8% under the paid rate, low in the range: not deep enough to wait.
            var r = SellHoldAdvice.Build(105m, 114m, Ramp(200m, 100m), Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
        }

        [Fact]
        public void Price_in_the_middle_with_no_trend_reads_sell()
        {
            // Flat at 150 with one old low and one old high: the middle of the range, on its average.
            var prices = Flat(200, 150m);
            prices[Today.AddDays(-150)] = 100m;
            prices[Today.AddDays(-140)] = 200m;
            var r = SellHoldAdvice.Build(150m, 150m, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.Equal(SellHoldReason.SellDefault, r.Reason);
            Assert.False(r.Uptrend);
            Assert.True(r.HoldAtOrBelow < 150m && r.SellAtOrAbove > 150m);
        }

        [Fact]
        public void A_deep_dip_far_below_the_paid_rate_but_mid_range_reads_sell()
        {
            // 150 is 25% under the paid 200, but it is the middle of the year and on its average:
            // nothing in history says it is cheap, so do not wait.
            var prices = Flat(200, 150m);
            prices[Today.AddDays(-150)] = 100m;
            prices[Today.AddDays(-140)] = 200m;
            var r = SellHoldAdvice.Build(150m, 200m, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
        }

        [Fact]
        public void A_jump_over_the_ninety_day_average_reads_sell_even_mid_range()
        {
            // Year high 300 long ago, then 100 for months; 120 is 20% over the average but low in the range.
            var prices = Flat(200, 100m);
            prices[Today.AddDays(-190)] = 300m;
            var r = SellHoldAdvice.Build(120m, 100m, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.Equal(SellHoldReason.SellPriceHigh, r.Reason);
            Assert.Equal(115m, r.SellAtOrAbove);
        }

        [Fact]
        public void A_clear_uptrend_that_is_not_yet_high_reads_hold_with_an_exit_price()
        {
            // Old high of 300, months at 100, then a steady climb to 115 over the last 30 days.
            var prices = UptrendPrices();
            var r = SellHoldAdvice.Build(115m, 100m, prices, Today)!;
            Assert.True(r.Uptrend);
            Assert.Equal(SellHoldVerdict.Hold, r.Verdict);
            Assert.Equal(SellHoldReason.HoldUptrend, r.Reason);

            // In profit: the exit is never under break-even.
            Assert.True(r.SellIfBelow >= 100m);
            Assert.True(r.SellIfBelow <= 115m);
        }

        [Fact]
        public void An_uptrend_exit_is_the_thirty_day_average_when_the_payment_is_still_under_water()
        {
            var r = SellHoldAdvice.Build(115m, 120m, UptrendPrices(), Today)!;
            Assert.Equal(SellHoldReason.HoldUptrend, r.Reason);
            Assert.Equal(r.Average30, r.SellIfBelow);
        }

        [Fact]
        public void A_high_price_reads_sell_even_in_an_uptrend()
        {
            var r = SellHoldAdvice.Build(190m, 100m, Ramp(100m, 200m), Today)!;
            Assert.Equal(SellHoldVerdict.Sell, r.Verdict);
            Assert.Equal(SellHoldReason.SellPriceHigh, r.Reason);
        }

        [Fact]
        public void Without_a_paid_rate_only_a_very_low_price_reads_hold()
        {
            // Months at 150, an old low of 95, and now a fall to 100: bottom of the range and far under the average.
            var prices = Flat(200, 150m);
            prices[Today.AddDays(-150)] = 95m;
            var low = SellHoldAdvice.Build(100m, null, prices, Today)!;
            Assert.Null(low.RateWhenPaid);
            Assert.Null(low.VsPaidPercent);
            Assert.Equal(SellHoldReason.HoldDeepDip, low.Reason);

            var flat = Flat(200, 150m);
            flat[Today.AddDays(-150)] = 100m;
            flat[Today.AddDays(-140)] = 200m;
            Assert.Equal(SellHoldVerdict.Sell, SellHoldAdvice.Build(150m, null, flat, Today)!.Verdict);
        }

        [Fact]
        public void Trigger_prices_match_the_verdict_tests()
        {
            var prices = Ramp(100m, 200m);
            var mid = SellHoldAdvice.Build(150m, null, prices, Today)!;
            var atSell = SellHoldAdvice.Build(mid.SellAtOrAbove, null, prices, Today)!;
            Assert.Equal(SellHoldVerdict.Sell, atSell.Verdict);
            Assert.Equal(SellHoldReason.SellPriceHigh, atSell.Reason);
        }

        private static Dictionary<DateTime, decimal> UptrendPrices()
        {
            var prices = Flat(200, 100m);
            prices[Today.AddDays(-190)] = 300m;
            for (int i = 1; i <= 30; i++)
            {
                // 30 days ago 101.95, yesterday 115.
                prices[Today.AddDays(-i)] = 115m - ((i - 1) * 0.45m);
            }

            return prices;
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
