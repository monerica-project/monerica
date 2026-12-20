using DirectoryManager.Utilities.Validation;

namespace DirectoryManager.Utilities.Tests.Validation
{
    public class HtmlFragmentValidationTests
    {
        [Theory]
        [InlineData("Good host <b>really</b> good")]
        [InlineData("then an unclosed fragment <b here for parser checking.")]
        [InlineData("fragment <img src=x onerror=alert(4340) with no closing bracket")]
        [InlineData("closing only </div")]
        [InlineData("spaced < script")]
        [InlineData("comment <!-- hidden")]
        [InlineData("encoded &lt;svg onload=x")]
        [InlineData("double encoded &amp;lt;iframe src=x")]
        [InlineData("<?xml version")]
        public void Tags_and_unclosed_fragments_are_caught(string text)
        {
            Assert.True(HtmlValidation.ContainsHtmlTagOrFragment(text));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Plain review text with no markup at all.")]
        [InlineData("Fees were < 1% and the swap took <10 minutes.")]
        [InlineData("Love this service <3")]
        [InlineData("Received 5 > 4 confirmations, price was 3 < 4.")]
        [InlineData("Arrow -> and <- both fine")]
        public void Plain_text_is_not_caught(string? text)
        {
            Assert.False(HtmlValidation.ContainsHtmlTagOrFragment(text));
        }
    }
}
