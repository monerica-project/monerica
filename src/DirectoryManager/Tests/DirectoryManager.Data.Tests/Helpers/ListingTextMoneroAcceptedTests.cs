using DirectoryManager.Data.Helpers;
using Xunit;

namespace DirectoryManager.Data.Tests.Helpers
{
    public class ListingTextMoneroAcceptedTests
    {
        [Theory]
        [InlineData("No-KYC VPS in 32 locations. Crypto only, XMR accepted.")]
        [InlineData("Handmade soap. Accepts Monero (XMR) and Bitcoin.")]
        [InlineData("Family bakery in Austin; we accept XMR at the counter.")]
        [InlineData("Organic coffee shipped worldwide. Pay with Monero at checkout.")]
        [InlineData("Monero payments accepted for all plans.")]
        [InlineData("Accepting XMR since 2019.")]
        public void FlagsMoneroAcceptedFiller(string text) => Assert.True(ListingText.SaysMoneroAccepted(text));

        [Theory]
        [InlineData("German crypto consultancy helping shops and individuals accept Monero (XMR).")]
        [InlineData("WordPress plugin for WooCommerce stores to accept Monero (XMR) payments.")]
        [InlineData("Directory of merchants that accept Monero (XMR).")]
        [InlineData("No-KYC KVM VPS and RDP in 32 locations with 1 Gbps+ ports.")]
        [InlineData(null)]
        public void AllowsOtherText(string? text) => Assert.False(ListingText.SaysMoneroAccepted(text));
    }
}
