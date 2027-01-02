using DirectoryManager.Data.Models;
using DirectoryManager.Web.Helpers;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DirectoryManager.Web.Tests.Validation
{
    /// <summary>
    /// Deposit-guarantee rows on the submit/edit/review forms: each row is optional, but a row is
    /// a PAIR — a proof link requires an amount and vice-versa; empty rows are ignored; links must
    /// be valid URLs. Happy + sad paths.
    /// </summary>
    public class GuaranteeValidationTests
    {
        private static ModelStateDictionary Validate(params GuaranteeItem[] items)
        {
            var ms = new ModelStateDictionary();
            GuaranteeValidation.ValidateGuarantees(items, ms);
            return ms;
        }

        [Fact] // HAPPY: a complete link+amount pair is valid.
        public void CompletePair_IsValid()
        {
            var ms = Validate(new GuaranteeItem { Link = "https://bitcointalk.org/thread", Amount = 1000m });
            Assert.True(ms.IsValid);
        }

        [Theory] // SAD: the proof must be on a third-party site, never the listing's own domain.
        [InlineData("https://example.com/guarantee")]
        [InlineData("https://www.example.com/proof")]
        [InlineData("https://status.example.com/deposit")]
        [InlineData("http://exampleonionaddress.onion/deposit")]
        public void LinkOnTheListingsOwnDomain_IsInvalid(string guaranteeLink)
        {
            var ms = new ModelStateDictionary();
            GuaranteeValidation.ValidateGuarantees(
                new[] { new GuaranteeItem { Link = guaranteeLink, Amount = 1000m } },
                ms,
                "https://example.com/swap", "http://exampleonionaddress.onion", null);

            Assert.False(ms.IsValid);
            Assert.Contains("third-party", ms["Guarantees[0].Link"]!.Errors[0].ErrorMessage);
        }

        [Theory] // HAPPY: third-party sites pass, including look-alike names that are different domains.
        [InlineData("https://bitcointalk.org/index.php?topic=1")]
        [InlineData("https://orangefren.com/guarantee")]
        [InlineData("https://notexample.com/proof")]
        public void LinkOnAThirdPartySite_IsValid(string guaranteeLink)
        {
            var ms = new ModelStateDictionary();
            GuaranteeValidation.ValidateGuarantees(
                new[] { new GuaranteeItem { Link = guaranteeLink, Amount = 1000m } },
                ms,
                "https://example.com/swap", string.Empty, null);

            Assert.True(ms.IsValid);
        }

        [Theory] // SAD: a transaction or wallet address does not show who holds the deposit.
        [InlineData("https://xmrchain.net/tx/dda4b68058e1d79bf229ad44654011420e6125a54df88a022a19373c108d5f75")]
        [InlineData("https://moneroblocks.info/tx/9174a4194d14d2dd45bb707b248c54988fd4b49e0bc028d90aa18da1d3ed65bf")]
        [InlineData("https://bscscan.com/tx/0x6b109235befcb37889ebeea4f872102fff017b9ccdd5e29ffc77bffcb10e8875")]
        [InlineData("https://mempool.space/tx/c98c62fedc622b41f07925deecef81ff49499cd2e681b0db8b728a45a4523c1f?mode=details")]
        [InlineData("https://www.blockchain.com/explorer/addresses/btc/1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa")]
        [InlineData("https://MEMPOOL.SPACE/address/1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa")]
        [InlineData("https://tronscan.org/#/transaction/853793d552635f533aa982b92b35b00e63a1c14e526154563a56315263547856")]
        [InlineData("https://explorer.unknown-coin.example/something")]
        [InlineData("https://unknown.example/address/1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa")]
        [InlineData("http://exampleonionaddress.onion/tx/c98c62fedc622b41f07925deecef81ff49499cd2e681b0db8b728a45a4523c1f")]
        public void BlockExplorerLink_IsInvalid(string guaranteeLink)
        {
            var ms = Validate(new GuaranteeItem { Link = guaranteeLink, Amount = 1000m });

            Assert.False(ms.IsValid);
            Assert.Contains("blockchain explorer", ms["Guarantees[0].Link"]!.Errors[0].ErrorMessage);
        }

        [Theory] // HAPPY: the third-party sites listings use today are not mistaken for explorers.
        [InlineData("https://orangefren.com/guarantee")]
        [InlineData("https://cyphergoat.com/partners/example")]
        [InlineData("https://antikyc.io/exchange/example")]
        [InlineData("https://kycnone.com/service/example")]
        [InlineData("https://bitcointalk.org/index.php?topic=5500000.msg65000000#msg65000000")]
        [InlineData("https://forum.exploit.in/topic/123456/")]
        [InlineData("https://kycless.cc/escrow")]
        [InlineData("https://xmr.club/services/example")]
        public void KnownGuarantorLink_IsValid(string guaranteeLink)
        {
            Assert.True(Validate(new GuaranteeItem { Link = guaranteeLink, Amount = 1000m }).IsValid);
        }

        [Fact] // HAPPY: blank rows are ignored (guarantees are optional).
        public void EmptyRows_AreIgnored()
        {
            var ms = Validate(new GuaranteeItem(), new GuaranteeItem { Link = "   ", Amount = null });
            Assert.True(ms.IsValid);
        }

        [Fact] // SAD: a link with no amount is a half-filled pair.
        public void LinkWithoutAmount_IsInvalid()
        {
            var ms = Validate(new GuaranteeItem { Link = "https://bitcointalk.org/thread", Amount = null });
            Assert.False(ms.IsValid);
            Assert.True(ms.ContainsKey("Guarantees[0].Amount"));
        }

        [Fact] // SAD: an amount with no link is a half-filled pair.
        public void AmountWithoutLink_IsInvalid()
        {
            var ms = Validate(new GuaranteeItem { Link = null, Amount = 500m });
            Assert.False(ms.IsValid);
            Assert.True(ms.ContainsKey("Guarantees[0].Link"));
        }

        [Fact] // SAD: a non-URL proof link is rejected.
        public void InvalidUrl_IsInvalid()
        {
            var ms = Validate(new GuaranteeItem { Link = "not a url", Amount = 500m });
            Assert.False(ms.IsValid);
            Assert.True(ms.ContainsKey("Guarantees[0].Link"));
        }

        [Fact] // SAD: amount <= 0 isn't a real amount, so a link with 0 needs an amount.
        public void ZeroAmount_WithLink_IsInvalid()
        {
            var ms = Validate(new GuaranteeItem { Link = "https://x.io", Amount = 0m });
            Assert.False(ms.IsValid);
            Assert.True(ms.ContainsKey("Guarantees[0].Amount"));
        }

        [Fact] // The second row's errors are keyed by its own index.
        public void SecondRowError_IsKeyedByIndex()
        {
            var ms = Validate(
                new GuaranteeItem { Link = "https://x.io", Amount = 100m }, // row 0 ok
                new GuaranteeItem { Link = "https://y.io", Amount = null }); // row 1 bad
            Assert.False(ms.IsValid);
            Assert.True(ms.ContainsKey("Guarantees[1].Amount"));
            Assert.False(ms.ContainsKey("Guarantees[0].Amount"));
        }
    }
}
