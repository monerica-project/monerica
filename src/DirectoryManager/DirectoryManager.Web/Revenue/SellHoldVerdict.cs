namespace DirectoryManager.Web.Revenue
{
    /// <summary>What the price history says about coins already received.</summary>
    public enum SellHoldVerdict
    {
        /// <summary>The price is high against its own history.</summary>
        Sell = 1,

        /// <summary>The price is in the middle of its history: no strong signal.</summary>
        SellPart = 2,

        /// <summary>The price is low against its own history.</summary>
        Hold = 3,
    }
}
