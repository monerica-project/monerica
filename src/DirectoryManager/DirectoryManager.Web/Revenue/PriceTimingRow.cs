using DirectoryManager.Data.Enums;

namespace DirectoryManager.Web.Revenue
{
    /// <summary>One paid invoice on the "payments vs. price" page.</summary>
    public class PriceTimingRow
    {
        public int SponsoredListingInvoiceId { get; set; }

        public DateTime PaidUtc { get; set; }

        public string ListingName { get; set; } = string.Empty;

        public SponsorshipType SponsorshipType { get; set; }

        /// <summary>Price before any discount (same as <see cref="UsdPaid"/> when there was none).</summary>
        public decimal ListPriceUsd { get; set; }

        public decimal DiscountPercent { get; set; }

        public decimal DiscountUsd { get; set; }

        /// <summary>The invoiced USD amount the customer paid.</summary>
        public decimal UsdPaid { get; set; }

        /// <summary>USD per 1 XMR locked for this payment. Null when unknown.</summary>
        public decimal? RateWhenPaid { get; set; }

        public decimal CoinReceived { get; set; }

        /// <summary>Average daily price over the 30 days before the payment. Null without enough price history.</summary>
        public decimal? Average30 { get; set; }

        /// <summary>How far the payment's rate was above (+) or below (-) <see cref="Average30"/>, in percent.</summary>
        public decimal? VsAverage30Percent { get; set; }

        /// <summary>Where the rate sat in the 30-day low-to-high range: 0 = at the low, 100 = at the high.</summary>
        public decimal? RangePosition { get; set; }

        /// <summary>The discount expressed in coins at the payment's rate (coins not received because of it).</summary>
        public decimal? DiscountInCoin { get; set; }

        public decimal? UsdNow { get; set; }

        public decimal? ChangeUsd => this.UsdNow - this.UsdPaid;

        public decimal? ChangePercent =>
            this.UsdNow.HasValue && this.UsdPaid > 0m ? (this.UsdNow.Value - this.UsdPaid) / this.UsdPaid * 100m : null;
    }
}
