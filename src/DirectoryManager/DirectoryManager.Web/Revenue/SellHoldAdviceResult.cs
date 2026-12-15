namespace DirectoryManager.Web.Revenue
{
    /// <summary>The sell-or-hold reading for one payment, with the figures it was worked out from.</summary>
    public class SellHoldAdviceResult
    {
        public SellHoldVerdict Verdict { get; set; }

        public decimal RateNow { get; set; }

        public decimal Average30 { get; set; }

        public decimal Average90 { get; set; }

        public decimal YearLow { get; set; }

        public decimal YearHigh { get; set; }

        /// <summary>Where the price sits between the year's low (0) and high (100).</summary>
        public decimal RangePosition { get; set; }

        /// <summary>The price against its 90-day average, in percent.</summary>
        public decimal VsAverage90Percent { get; set; }

        /// <summary>The lowest price at which the reading becomes Sell.</summary>
        public decimal SellAtOrAbove { get; set; }

        /// <summary>The highest price at which the reading becomes Hold.</summary>
        public decimal HoldAtOrBelow { get; set; }

        /// <summary>The rate this payment was received at; selling above it beats the invoice's dollar price.</summary>
        public decimal? RateWhenPaid { get; set; }

        /// <summary>Days of price history used.</summary>
        public int DaysOfHistory { get; set; }
    }
}
