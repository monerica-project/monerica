namespace DirectoryManager.Web.Revenue
{
    /// <summary>The sell-or-hold reading for one payment, with the figures it was worked out from.</summary>
    public class SellHoldAdviceResult
    {
        public SellHoldVerdict Verdict { get; set; }

        public SellHoldReason Reason { get; set; }

        public decimal Average7 { get; set; }

        /// <summary>True when the 7-day average is over the 30-day, the 30-day is clearly over the 90-day, and the price is at or over the 30-day.</summary>
        public bool Uptrend { get; set; }

        /// <summary>The price against the rate this payment came in at, in percent; null when that rate is unknown.</summary>
        public decimal? VsPaidPercent { get; set; }

        /// <summary>For an uptrend Hold: sell as soon as the price falls below this.</summary>
        public decimal? SellIfBelow { get; set; }

        public decimal RateNow { get; set; }

        public decimal Average30 { get; set; }

        public decimal Average90 { get; set; }

        public decimal YearLow { get; set; }

        public decimal YearHigh { get; set; }

        /// <summary>Where the price sits between the year's low (0) and high (100).</summary>
        public decimal RangePosition { get; set; }

        /// <summary>The price against its 90-day average, in percent.</summary>
        public decimal VsAverage90Percent { get; set; }

        /// <summary>At or above this price the reading is always Sell (the price is high against its history).</summary>
        public decimal SellAtOrAbove { get; set; }

        /// <summary>The highest price at which the deep-dip Hold applies.</summary>
        public decimal HoldAtOrBelow { get; set; }

        /// <summary>The rate this payment was received at; selling above it beats the invoice's dollar price.</summary>
        public decimal? RateWhenPaid { get; set; }

        /// <summary>Days of price history used.</summary>
        public int DaysOfHistory { get; set; }
    }
}
