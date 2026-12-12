using DirectoryManager.Utilities.Helpers;
using Xunit;

namespace DirectoryManager.Utilities.Tests.Helpers
{
    /// <summary>
    /// Emails at the listing's own domain are business contact info and stay visible in reviews
    /// and replies (e.g. support@byfiswap.io on the ByFiSwap page). Personal addresses stay masked.
    /// </summary>
    public class ListingEmailUnmaskTests
    {
        [Theory]
        [InlineData("https://byfiswap.io", "byfiswap.io")]
        [InlineData("https://www.ByFiSwap.io/en?ref=1", "byfiswap.io")]
        [InlineData("byfiswap.io", "byfiswap.io")]
        [InlineData("http://abcdefghijklmnop.onion", null)]
        [InlineData("http://example.i2p", null)]
        [InlineData("http://192.168.1.10", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ListingEmailDomain_ParsesHost(string? link, string? expected)
            => Assert.Equal(expected, StringHelpers.ListingEmailDomain(link));

        [Fact]
        public void ListingDomainEmail_IsShownUnmasked()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml(
                "Please email support@byfiswap.io with your order ID.", ugcContent: true, listingLink: "https://byfiswap.io");

            Assert.Contains("support@byfiswap.io", html);
            Assert.DoesNotContain("s*****t", html);
        }

        [Fact]
        public void SubdomainEmail_IsShownUnmasked()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml(
                "help@mail.byfiswap.io", ugcContent: true, listingLink: "https://byfiswap.io");

            Assert.Contains("help@mail.byfiswap.io", html);
        }

        [Fact]
        public void PersonalEmail_StaysMasked()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml(
                "me: johnsmith@gmail.com", ugcContent: true, listingLink: "https://byfiswap.io");

            Assert.DoesNotContain("johnsmith@gmail.com", html);
            Assert.Contains("j*******h@gmail.com", html);
        }

        [Fact]
        public void LookalikeDomain_StaysMasked()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml(
                "support@notbyfiswap.io support@byfiswap.io.evil.com", ugcContent: true, listingLink: "https://byfiswap.io");

            Assert.DoesNotContain("support@notbyfiswap.io", html);
            Assert.DoesNotContain("support@byfiswap.io.evil.com", html);
        }

        [Fact]
        public void NoListingLink_MasksAsBefore()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml("support@byfiswap.io", ugcContent: true);

            Assert.Contains("s*****t@byfiswap.io", html);
        }

        [Fact]
        public void ObfuscatedListingEmail_IsShownUnmasked()
        {
            var html = StringHelpers.RenderBodyWithLinksHtml(
                "support [at] byfiswap.io", ugcContent: true, listingLink: "https://byfiswap.io");

            Assert.Contains("support@byfiswap.io", html);
        }

        [Fact]
        public void Snippet_KeepsListingEmail_MasksPersonal()
        {
            var text = StringHelpers.AnonymizeEmailsInText(
                "email support@byfiswap.io or johnsmith@gmail.com", "https://byfiswap.io");

            Assert.Contains("support@byfiswap.io", text);
            Assert.Contains("j*******h@gmail.com", text);
        }
    }
}
