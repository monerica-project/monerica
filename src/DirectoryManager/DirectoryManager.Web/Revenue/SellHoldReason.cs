namespace DirectoryManager.Web.Revenue
{
    /// <summary>Why the reading came out as it did.</summary>
    public enum SellHoldReason
    {
        /// <summary>No strong reason to hold, so sell (the default).</summary>
        SellDefault = 0,

        /// <summary>The price is high against its own past year: sell.</summary>
        SellPriceHigh = 1,

        /// <summary>The price is far below the rate these coins came in at and low against its history: hold.</summary>
        HoldDeepDip = 2,

        /// <summary>The price is in a clear uptrend and not yet high: hold while the trend lasts.</summary>
        HoldUptrend = 3,
    }
}
