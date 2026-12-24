using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Tests.Validation
{
    public class ReviewOrderProofRulesTests
    {
        [Theory]
        [InlineData("https://pablo.cash/en/swap/", false)]
        [InlineData("https://pablo.cash/", false)]
        [InlineData("https://exchange.example/exchange", false)]
        [InlineData("https://pablo.cash/en/swap/6C0Q-GQI3-JMNG", true)]
        [InlineData("https://www.bitswitch.io/exchange/vwoLvBT5TFB", true)]
        [InlineData("https://sageswap.io/transaction/dfbfd721-6e92-40a0-9be8-3af5e158c81c/guarantee", true)]
        [InlineData("https://moneroswap.net/MSW-6WF3-5KAT#eyJkIjoiODc4d2laYzZaTURq", true)]
        [InlineData("https://exchange.example/order?id=83920174", true)]
        [InlineData("https://trocador.app/en/checkout/pXvhJrKUaH", true)]
        [InlineData("https://trocador.app/en/checkout/KuHXXsaeGq", true)]
        [InlineData("https://exchange.example/order/kqzvbtrm", true)]
        [InlineData("https://exchange.example/order/12345", true)]
        [InlineData("https://exchange.example/o/Ab1", true)]
        [InlineData("https://exchange.example/order?id=77", true)]
        [InlineData("not a link", false)]
        [InlineData("https://exchange.example/en/exchange/status", false)]
        [InlineData("https://trocador.app/en/Checkout/", false)]
        [InlineData("", false)]
        public void Order_link_must_point_at_one_order(string url, bool expected)
        {
            Assert.Equal(expected, ReviewOrderProofRules.LooksLikeOwnOrderLink(url));
        }

        [Theory]
        [InlineData("bc1qxy2kgdygjrsqtzq2n0yrf2493p83kkfjhx0wlh", true)]
        [InlineData("1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa", true)]
        [InlineData("0x52908400098527886E0F7030069857D2E4169EE7 sent from my Ledger", true)]
        [InlineData("888tNkZrPN6JsEgekjMnABU4TBzc2Dt29EPAvkRxbANsAnjyPbb3iQ1YBRk1UXcdRsiKc9dhwMVgN5S9cQUiyoogDavup3H", true)]
        [InlineData("https://pablo.cash/en/swap/6C0Q-GQI3-JMNG\nmoderator, please do not share my order URL with public.", false)]
        [InlineData("order id 12345", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Details_must_contain_a_wallet_address(string? text, bool expected)
        {
            Assert.Equal(expected, ReviewOrderProofRules.ContainsWalletAddress(text));
        }

        [Theory]
        [InlineData("http://152-53-225-73.sslip.io/order/A4637Z2", true)]
        [InlineData("http://127-0-0-1.152-53-225-73.sslip.io/order/4356", true)]
        [InlineData("https://10.0.0.1.nip.io/order/1", true)]
        [InlineData("http://152.53.225.73/order/A4637Z2", true)]
        [InlineData("https://exchange.example.com/order/AB12-CD34", false)]
        [InlineData("http://abcdefghijklmnopqrstuvwxyz234567abcdefghijklmnopqrstuvwx.onion/order/1", false)]
        [InlineData("", false)]
        public void IsOnTestingHost_RefusesIpAndWildcardDnsAddresses(string url, bool expected)
        {
            Assert.Equal(expected, ReviewOrderProofRules.IsOnTestingHost(url));
        }
    }
}
