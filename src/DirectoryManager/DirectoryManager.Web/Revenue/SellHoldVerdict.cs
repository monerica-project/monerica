namespace DirectoryManager.Web.Revenue
{
    /// <summary>What to do with coins already received. Sell is the default; Hold needs a strong reason.</summary>
    public enum SellHoldVerdict
    {
        /// <summary>Turn the coins into dollars now.</summary>
        Sell = 1,

        /// <summary>Keep the coins for now: a deep dip below the paid rate, or a clear uptrend.</summary>
        Hold = 3,
    }
}
