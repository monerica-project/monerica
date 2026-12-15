using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Web.Models.Reports;

namespace DirectoryManager.Web.Tests.Revenue
{
    public class PaymentValueRowTests
    {
        private static SponsoredListingInvoice Invoice(decimal usd, decimal paidXmr, decimal outcomeXmr, decimal rate = 0m) =>
            new()
            {
                SponsoredListingInvoiceId = 7,
                Currency = Currency.USD,
                Amount = usd,
                PaidInCurrency = Currency.XMR,
                PaidAmount = paidXmr,
                OutcomeAmount = outcomeXmr,
                PaymentRate = rate,
            };

        [Fact]
        public void PriceUp_IsAGain()
        {
            var row = PaymentValueRow.From(Invoice(300m, 1m, 1m, 300m), 345m);

            Assert.Equal(345m, row.UsdNow);
            Assert.Equal(45m, row.ChangeUsd);
            Assert.Equal(15m, row.ChangePercent);
            Assert.Equal(300m, row.UsdPerXmrWhenPaid);
        }

        [Fact]
        public void PriceDown_IsALoss()
        {
            var row = PaymentValueRow.From(Invoice(400m, 1m, 1m, 400m), 350m);

            Assert.Equal(-50m, row.ChangeUsd);
            Assert.Equal(-12.5m, row.ChangePercent);
        }

        [Fact]
        public void UsesXmrReceivedAfterFees_WhenKnown()
        {
            // Customer paid 1 XMR, the processor passed on 0.98.
            var row = PaymentValueRow.From(Invoice(300m, 1m, 0.98m), 300m);

            Assert.Equal(0.98m, row.XmrReceived);
            Assert.Equal(294m, row.UsdNow);
            Assert.Equal(-6m, row.ChangeUsd);
            Assert.Equal(300m, row.UsdPerXmrWhenPaid); // no captured rate: implied from the amounts
        }

        [Fact]
        public void FallsBackToPaidAmount_WhenNoOutcome()
        {
            var row = PaymentValueRow.From(Invoice(300m, 1m, 0m), 330m);

            Assert.Equal(1m, row.XmrReceived);
            Assert.Equal(30m, row.ChangeUsd);
        }

        [Fact]
        public void NoCurrentPrice_LeavesValueAndChangeEmpty()
        {
            var row = PaymentValueRow.From(Invoice(300m, 1m, 1m), null);

            Assert.Null(row.UsdNow);
            Assert.Null(row.ChangeUsd);
            Assert.Null(row.ChangePercent);
        }

        [Fact]
        public void NotPaidInXmr_HasNoValueNow()
        {
            var inv = Invoice(300m, 0.004m, 0.004m);
            inv.PaidInCurrency = Currency.BTC;

            var row = PaymentValueRow.From(inv, 350m);

            Assert.Equal(0m, row.XmrReceived);
            Assert.Null(row.UsdNow);
            Assert.Null(row.UsdPerXmrWhenPaid);
        }
    }
}
