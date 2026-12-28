using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class AdditionalSubcategoryLinksTests
    {
        private const string Site = "https://example.com";
        private const string Tor = "http://exampleonion.onion/";

        [Theory]
        [InlineData(null)]
        [InlineData("  ")]
        [InlineData("https://www.Example.com/")]
        [InlineData("http://exampleonion.onion")]
        public void BlankOrSameAsAMainLink_IsNotRepeated(string? own) =>
            Assert.Null(AdditionalSubcategoryLinks.OwnOrNull(own, Site, Tor, null));

        [Theory]
        [InlineData("https://example.com/esim")]
        [InlineData("http://exampleonion.onion/esim")]
        [InlineData("https://example.com/#gui")]
        public void DifferentLink_IsShown(string own) =>
            Assert.Equal(own, AdditionalSubcategoryLinks.OwnOrNull(own + " ", Site, Tor, null));
    }
}
