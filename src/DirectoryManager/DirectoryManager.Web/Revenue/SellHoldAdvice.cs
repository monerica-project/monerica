namespace DirectoryManager.Web.Revenue
{
    /// <summary>
    /// A fixed rule of thumb for coins already received, biased toward selling: the aim is to never
    /// end up with fewer dollars than the invoice was worth. The reading is Sell unless there is a
    /// strong reason to hold: the price has dipped far below the rate the payment came in at and is
    /// low against its own history, or it is in a clear uptrend and not yet high. It reads history
    /// only and predicts nothing.
    /// </summary>
    public static class SellHoldAdvice
    {
        /// <summary>Days of daily prices the reading looks back over.</summary>
        public const int HistoryDays = 365;

        /// <summary>Fewest daily prices needed before any reading is given.</summary>
        public const int MinHistoryPoints = 90;

        /// <summary>Always sell when the price is in the top 30% of the year's range.</summary>
        public const decimal SellRangePosition = 70m;

        /// <summary>"Low against history" is the bottom 30% of the year's range.</summary>
        public const decimal HoldRangePosition = 30m;

        /// <summary>Always sell at 15% above the 90-day average; "low against history" is 15% below it.</summary>
        public const decimal AverageBandPercent = 15m;

        /// <summary>A dip only counts as deep when the price is at least this far below the rate when paid.</summary>
        public const decimal DeepDipPercent = 15m;

        /// <summary>With no paid rate to compare, a dip must be in the bottom 20% of the year's range as well.</summary>
        public const decimal NoPaidRateRangePosition = 20m;

        /// <summary>An uptrend needs the 30-day average at least this far above the 90-day average.</summary>
        public const decimal UptrendAveragePercent = 5m;

        /// <param name="rateNow">The current price in USD.</param>
        /// <param name="rateWhenPaid">The rate the payment was received at, when known.</param>
        /// <param name="dailyPrices">USD price per UTC day.</param>
        /// <param name="todayUtc">Today; history after it is ignored.</param>
        /// <returns>The reading, or null when there is no current price or too little history.</returns>
        public static SellHoldAdviceResult? Build(
            decimal? rateNow,
            decimal? rateWhenPaid,
            IReadOnlyDictionary<DateTime, decimal> dailyPrices,
            DateTime todayUtc)
        {
            if (rateNow is not > 0m)
            {
                return null;
            }

            var from = todayUtc.Date.AddDays(-HistoryDays);
            var history = dailyPrices
                .Where(p => p.Key >= from && p.Key <= todayUtc.Date && p.Value > 0m)
                .OrderBy(p => p.Key)
                .Select(p => p.Value)
                .ToList();
            if (history.Count < MinHistoryPoints)
            {
                return null;
            }

            var now = rateNow.Value;
            var low = Math.Min(history.Min(), now);
            var high = Math.Max(history.Max(), now);
            var avg30 = history.TakeLast(30).Average();
            var avg90 = history.TakeLast(90).Average();
            var range = high - low;
            var position = range > 0m ? (now - low) / range * 100m : 50m;
            var vs90 = ((now / avg90) - 1m) * 100m;

            var avg7 = history.TakeLast(7).Average();
            var paid = rateWhenPaid is > 0m ? rateWhenPaid : null;
            decimal? vsPaid = paid.HasValue ? ((now / paid.Value) - 1m) * 100m : null;

            // High against history: either test alone is enough, so the trigger is the nearer of the two.
            var sellAt = Math.Min(low + (range * SellRangePosition / 100m), avg90 * (1m + (AverageBandPercent / 100m)));
            bool priceHigh = position >= SellRangePosition || vs90 >= AverageBandPercent;

            // Deep dip: far under the paid rate AND low against history. With no paid rate, both
            // history tests must agree and the range test is stricter.
            var lowBand = avg90 * (1m - (AverageBandPercent / 100m));
            decimal holdAt;
            bool deepDip;
            if (paid.HasValue)
            {
                var historyLow = Math.Max(low + (range * HoldRangePosition / 100m), lowBand);
                holdAt = Math.Min(paid.Value * (1m - (DeepDipPercent / 100m)), historyLow);
                deepDip = vsPaid <= -DeepDipPercent && (position <= HoldRangePosition || vs90 <= -AverageBandPercent);
            }
            else
            {
                holdAt = Math.Min(low + (range * NoPaidRateRangePosition / 100m), lowBand);
                deepDip = position <= NoPaidRateRangePosition && vs90 <= -AverageBandPercent;
            }

            bool uptrend = avg7 > avg30
                && avg30 >= avg90 * (1m + (UptrendAveragePercent / 100m))
                && now >= avg30;

            SellHoldVerdict verdict = SellHoldVerdict.Sell;
            SellHoldReason reason = SellHoldReason.SellDefault;
            decimal? sellIfBelow = null;
            if (priceHigh)
            {
                reason = SellHoldReason.SellPriceHigh;
            }
            else if (deepDip)
            {
                verdict = SellHoldVerdict.Hold;
                reason = SellHoldReason.HoldDeepDip;
            }
            else if (uptrend)
            {
                verdict = SellHoldVerdict.Hold;
                reason = SellHoldReason.HoldUptrend;

                // Leave when the trend breaks; in profit, never let it fall back under break-even.
                sellIfBelow = paid.HasValue && now >= paid.Value ? Math.Max(avg30, paid.Value) : avg30;
            }

            return new SellHoldAdviceResult
            {
                Verdict = verdict,
                Reason = reason,
                Average7 = avg7,
                Uptrend = uptrend,
                VsPaidPercent = vsPaid,
                SellIfBelow = sellIfBelow,
                RateNow = now,
                Average30 = avg30,
                Average90 = avg90,
                YearLow = low,
                YearHigh = high,
                RangePosition = position,
                VsAverage90Percent = vs90,
                SellAtOrAbove = sellAt,
                HoldAtOrBelow = Math.Min(holdAt, sellAt),
                RateWhenPaid = paid,
                DaysOfHistory = history.Count,
            };
        }
    }
}
