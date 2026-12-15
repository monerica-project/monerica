using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;

namespace DirectoryManager.Web.Models.Reports
{
    /// <summary>
    /// One paid invoice on the invoice report: what it was worth in USD when paid and what the
    /// Monero received for it is worth at the current price (as if the coins were never sold).
    /// </summary>
    public class PaymentValueRow
    {
        public int SponsoredListingInvoiceId { get; set; }

        public DateTime PaidDateUtc { get; set; }

        public string ListingName { get; set; } = string.Empty;

        public SponsorshipType SponsorshipType { get; set; }

        /// <summary>USD value of the payment when it was made (the invoiced amount).</summary>
        public decimal UsdWhenPaid { get; set; }

        /// <summary>XMR received (after processor fees when known). 0 when not paid in XMR.</summary>
        public decimal XmrReceived { get; set; }

        /// <summary>USD per 1 XMR at payment time. Null when it cannot be worked out.</summary>
        public decimal? UsdPerXmrWhenPaid { get; set; }

        /// <summary>USD value of <see cref="XmrReceived"/> at the current price. Null without a price or XMR amount.</summary>
        public decimal? UsdNow { get; set; }

        /// <summary><see cref="UsdNow"/> minus <see cref="UsdWhenPaid"/>: positive = gained value.</summary>
        public decimal? ChangeUsd => this.UsdNow - this.UsdWhenPaid;

        public decimal? ChangePercent =>
            this.UsdNow.HasValue && this.UsdWhenPaid > 0m
                ? (this.UsdNow.Value - this.UsdWhenPaid) / this.UsdWhenPaid * 100m
                : null;

        /// <param name="inv">A paid invoice.</param>
        /// <param name="currentUsdPerXmr">Current XMR price in USD, or null when unknown.</param>
        /// <returns>The row for the invoice.</returns>
        public static PaymentValueRow From(SponsoredListingInvoice inv, decimal? currentUsdPerXmr)
        {
            var paidInXmr = inv.PaidInCurrency == Currency.XMR;
            var xmr = !paidInXmr ? 0m : inv.OutcomeAmount > 0m ? inv.OutcomeAmount : inv.PaidAmount;
            var usd = inv.Currency == Currency.USD ? inv.Amount : 0m;

            decimal? rateThen = null;
            if (paidInXmr && inv.Currency == Currency.USD)
            {
                rateThen = inv.PaymentRate > 0m ? inv.PaymentRate
                    : inv.PaidAmount > 0m ? inv.Amount / inv.PaidAmount
                    : null;
            }

            return new PaymentValueRow
            {
                SponsoredListingInvoiceId = inv.SponsoredListingInvoiceId,
                PaidDateUtc = inv.CreateDate,
                ListingName = inv.DirectoryEntry?.Name ?? string.Empty,
                SponsorshipType = inv.SponsorshipType,
                UsdWhenPaid = usd,
                XmrReceived = xmr,
                UsdPerXmrWhenPaid = rateThen,
                UsdNow = currentUsdPerXmr is > 0m && xmr > 0m && usd > 0m ? xmr * currentUsdPerXmr.Value : null,
            };
        }
    }
}
