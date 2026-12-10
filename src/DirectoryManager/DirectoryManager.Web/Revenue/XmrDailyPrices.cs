namespace DirectoryManager.Web.Revenue
{
    /// <summary>Picks the XMR/USD price to value a wallet payment from a set of daily prices.</summary>
    public static class XmrDailyPrices
    {
        /// <summary>How many days away a price may be when the payment's own day has none.</summary>
        public const int MaxNearbyDays = 3;

        /// <param name="prices">USD price per UTC day (keys are dates at midnight).</param>
        /// <returns>The price and "daily" for the same day, "nearby day" for the closest day within
        /// <see cref="MaxNearbyDays"/>, or null when nothing is close enough.</returns>
        public static (decimal Price, string Source)? PriceFor(DateTime occurredUtc, IReadOnlyDictionary<DateTime, decimal> prices)
        {
            var day = occurredUtc.Date;
            if (prices.TryGetValue(day, out var same) && same > 0)
            {
                return (same, "daily");
            }

            for (int i = 1; i <= MaxNearbyDays; i++)
            {
                // Earlier day first: the price was known when the payment arrived.
                if (prices.TryGetValue(day.AddDays(-i), out var before) && before > 0)
                {
                    return (before, "nearby day");
                }

                if (prices.TryGetValue(day.AddDays(i), out var after) && after > 0)
                {
                    return (after, "nearby day");
                }
            }

            return null;
        }
    }
}
