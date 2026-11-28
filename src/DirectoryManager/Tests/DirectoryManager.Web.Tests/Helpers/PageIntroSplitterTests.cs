using DirectoryManager.Web.Helpers;
using Xunit;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class PageIntroSplitterTests
    {
        [Fact]
        public void FirstParagraphLeads_RestMovesBelow()
        {
            var (lead, more) = PageIntroSplitter.Split("<p>Intro.</p><p>See <a href=\"/x\">x</a>.</p><p>Guides: y</p>");
            Assert.Equal("<p>Intro.</p>", lead);
            Assert.Equal("<p>See <a href=\"/x\">x</a>.</p><p>Guides: y</p>", more);
        }

        [Theory]
        [InlineData("Plain text intro.")]
        [InlineData("<p>Only one paragraph.</p>")]
        [InlineData("<ul><li>a</li></ul>")]
        [InlineData("")]
        public void SingleBlockOrPlainText_StaysWhole(string html)
        {
            var (lead, more) = PageIntroSplitter.Split(html);
            Assert.Equal(html, lead);
            Assert.Equal(string.Empty, more);
        }
    }
}
