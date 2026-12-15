namespace DirectoryManager.Web.Revenue
{
    /// <summary>Everything the "payments vs. price" page and its charts show for one date window.</summary>
    public class PriceTimingResult
    {
        public List<PriceTimingRow> Rows { get; set; } = new();

        /// <summary>Daily USD price inside the window, oldest first.</summary>
        public List<(DateTime Day, decimal Usd)> Prices { get; set; } = new();

        public decimal? CurrentRate { get; set; }

        public decimal TotalUsd { get; set; }

        public decimal TotalCoin { get; set; }

        /// <summary>USD paid divided by coins received: the average rate customers actually paid at.</summary>
        public decimal? AverageRatePaid { get; set; }

        /// <summary>Plain average of the daily price over the window.</summary>
        public decimal? AverageMarketPrice { get; set; }

        /// <summary><see cref="AverageRatePaid"/> against <see cref="AverageMarketPrice"/>, in percent.</summary>
        public decimal? RatePaidVsMarketPercent { get; set; }

        public int PaidAboveAverageCount { get; set; }

        public int PaidBelowAverageCount { get; set; }

        public decimal UsdPaidAboveAverage { get; set; }

        public decimal UsdPaidBelowAverage { get; set; }

        /// <summary>USD-weighted average of the rows' <see cref="PriceTimingRow.VsAverage30Percent"/>.</summary>
        public decimal? WeightedVsAverage30Percent { get; set; }

        public int DiscountedCount { get; set; }

        public decimal TotalDiscountUsd { get; set; }

        public decimal TotalListPriceUsd { get; set; }

        /// <summary>USD-weighted timing figure for discounted payments only.</summary>
        public decimal? DiscountedVsAverage30Percent { get; set; }

        /// <summary>USD-weighted timing figure for full-price payments only.</summary>
        public decimal? FullPriceVsAverage30Percent { get; set; }

        public decimal? TotalUsdNow { get; set; }
    }
}
