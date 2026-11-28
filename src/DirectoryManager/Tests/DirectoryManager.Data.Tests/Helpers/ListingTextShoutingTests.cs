using DirectoryManager.Data.Helpers;
using Xunit;

namespace DirectoryManager.Data.Tests.Helpers
{
    public class ListingTextShoutingTests
    {
        [Theory]
        [InlineData("HIGH-RISK INFRASTRUCTURE DISTRIBUTED FAILOVER NETWORK STRONG DOMAINS VPS & RDP REAL 1Gbps+ UPLINK")]
        [InlineData("BEST PRIVATE EXCHANGE ANONYMOUS SWAPS")]
        [InlineData("Fast swaps. INSTANT ANONYMOUS PRIVATE EXCHANGE.")]
        public void FlagsTextWrittenInCapitals(string text) => Assert.True(ListingText.IsShouting(text));

        [Theory]
        [InlineData("Trade XMR with 30+ pairs including BTC, ETH, USDT, BNB, DOGE, TRX, MATIC, ARRR, DAI, SHIB, and more.")]
        [InlineData("No-KYC VPS and RDP hosting paid in XMR, with servers in 32 locations.")]
        [InlineData("use code \"MONERICA\"")]
        [InlineData("Accepts MONERO and BITCOIN for hosting plans in Iceland.")]
        [InlineData("")]
        [InlineData(null)]
        public void AllowsNormalText(string? text) => Assert.False(ListingText.IsShouting(text));
    }
}
