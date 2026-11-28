using DirectoryManager.Web.Helpers;
using Xunit;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class AdminHtmlInputTests
    {
        [Theory]
        [InlineData("<script>alert(1)</script>")]
        [InlineData("<img src=x onerror=alert(1)>")]
        [InlineData("<a href=\"javascript:alert(1)\">x</a>")]
        [InlineData("<a href=\"java&#9;script:alert(1)\">x</a>")]
        [InlineData("<a href=\"data:text/html,<script>alert(1)</script>\">x</a>")]
        [InlineData("<b onclick=\"alert(1)\">x</b>")]
        [InlineData("<svg onload=alert(1)></svg>")]
        [InlineData("<iframe src=\"https://example.com\"></iframe>")]
        [InlineData("<p style=\"background:url(javascript:alert(1))\">x</p>")]
        [InlineData("<form action=\"https://example.com\"><input name=a></form>")]
        [InlineData("<math><mtext><script>alert(1)</script></mtext></math>")]
        [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=https://example.com\">")]
        [InlineData("<SCRIPT SRC=//example.com/x.js></SCRIPT>")]
        [InlineData("<a href=\"vbscript:msgbox(1)\">x</a>")]
        public void Clean_RemovesEverythingThatCanRun(string payload)
        {
            var cleaned = AdminHtmlInput.Clean("Intro " + payload + " outro") ?? string.Empty;
            var lower = cleaned.ToLowerInvariant();

            Assert.DoesNotContain("<script", lower);
            Assert.DoesNotContain("javascript:", lower);
            Assert.DoesNotContain("vbscript:", lower);
            Assert.DoesNotContain("data:", lower);
            Assert.DoesNotContain("onerror", lower);
            Assert.DoesNotContain("onclick", lower);
            Assert.DoesNotContain("onload", lower);
            Assert.DoesNotContain("<img", lower);
            Assert.DoesNotContain("<svg", lower);
            Assert.DoesNotContain("<iframe", lower);
            Assert.DoesNotContain("<form", lower);
            Assert.DoesNotContain("<meta", lower);
            Assert.DoesNotContain("style=", lower);
            Assert.Contains("Intro", cleaned);
        }

        [Fact]
        public void Clean_KeepsAllowedFormattingAndLinks()
        {
            var cleaned = AdminHtmlInput.Clean("<p>See <a href=\"/exchanges\">exchanges</a> and <b>swaps</b>.</p>");

            Assert.Contains("<a href=\"/exchanges\"", cleaned);
            Assert.Contains("<b>swaps</b>", cleaned);
        }

        [Theory]
        [InlineData("Buy & sell Monero")]
        [InlineData("Fees > 1% are flagged")]
        [InlineData("  padded  ")]
        public void Clean_LeavesPlainTextAsTyped(string input)
        {
            Assert.Equal(input.Trim(), AdminHtmlInput.Clean(input));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Clean_HandlesEmpty(string? input)
        {
            Assert.True(string.IsNullOrEmpty(AdminHtmlInput.Clean(input)));
        }

        [Fact]
        public void Clean_IsStable_WhenSavedTwice()
        {
            var once = AdminHtmlInput.Clean("<p>A &amp; B <a href=\"https://example.com\">link</a></p>");
            Assert.Equal(once, AdminHtmlInput.Clean(once));
        }
    }
}
