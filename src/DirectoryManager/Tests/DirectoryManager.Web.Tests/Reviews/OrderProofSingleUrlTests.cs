using DirectoryManager.Web.Controllers;

namespace DirectoryManager.Web.Tests.Reviews
{
    public class OrderProofSingleUrlTests
    {
        [Theory]
        [InlineData("https://xmr.sarl/  https://ibb.co/cSkcLkTY")]
        [InlineData("https://xmr.sarl/ https://ibb.co/abc")]
        [InlineData("https://xmr.sarl/\nhttps://ibb.co/abc")]
        [InlineData("https://shop.example/orders/1,https://ibb.co/abc")]
        [InlineData("shop.example/orders/1 ibb.co/abc")]
        public void Rejects_more_than_one_link(string input)
        {
            Assert.False(DirectoryEntryReviewsController.TryNormalizeOrderProofUrl(input, out var url));
            Assert.Null(url);
        }

        [Theory]
        [InlineData("https://shop.example.com/orders/123", "https://shop.example.com/orders/123")]
        [InlineData("  https://shop.example.com/orders/123  ", "https://shop.example.com/orders/123")]
        [InlineData("shop.example.com/orders/123", "https://shop.example.com/orders/123")]
        public void Accepts_a_single_link(string input, string expected)
        {
            Assert.True(DirectoryEntryReviewsController.TryNormalizeOrderProofUrl(input, out var url));
            Assert.Equal(expected, url);
        }

        [Fact]
        public void Blank_is_allowed()
        {
            Assert.True(DirectoryEntryReviewsController.TryNormalizeOrderProofUrl("  ", out var url));
            Assert.Null(url);
        }
    }
}
