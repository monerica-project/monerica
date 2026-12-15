namespace DirectoryManager.Web.Revenue
{
    /// <summary>
    /// A fixed rule of thumb for coins already received: sell when the price is high against its own past
    /// year, hold when it is low. It reads history only and predicts nothing.
    /// </summary>
    public static class SellHoldAdvice
    {
        /// <summary>Days of daily prices the reading looks back over.</summary>
        public const int HistoryDays = 365;

        /// <summary>Fewest daily prices needed before any reading is given.</summary>
        public const int MinHistoryPoints = 90;

        /// <summary>Sell when the price is in the top 30% of the year's range.</summary>
        public const decimal SellRangePosition = 70m;

        /// <summary>Hold when the price is in the bottom 30% of the year's range.</summary>
        public const decimal HoldRangePosition = 30m;

        /// <summary>Sell at 15% above the 90-day average; hold at 15% below it.</summary>
        public const decimal AverageBandPercent = 15m;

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

            // Either test alone is enough, so the trigger price is the nearer of the two.
            var sellAt = Math.Min(low + (range * SellRangePosition / 100m), avg90 * (1m + (AverageBandPercent / 100m)));
            var holdAt = Math.Max(low + (range * HoldRangePosition / 100m), avg90 * (1m - (AverageBandPercent / 100m)));

            SellHoldVerdict verdict;
            if (position >= SellRangePosition || vs90 >= AverageBandPercent)
            {
                verdict = SellHoldVerdict.Sell;
            }
            else if (position <= HoldRangePosition || vs90 <= -AverageBandPercent)
            {
                verdict = SellHoldVerdict.Hold;
            }
            else
            {
                verdict = SellHoldVerdict.SellPart;
            }

            return new SellHoldAdviceResult
            {
                Verdict = verdict,
                RateNow = now,
                Average30 = avg30,
                Average90 = avg90,
                YearLow = low,
                YearHigh = high,
                RangePosition = position,
                VsAverage90Percent = vs90,
                SellAtOrAbove = sellAt,
                HoldAtOrBelow = Math.Min(holdAt, sellAt),
                RateWhenPaid = rateWhenPaid is > 0m ? rateWhenPaid : null,
                DaysOfHistory = history.Count,
            };
        }
    }
}
