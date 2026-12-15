using DirectoryManager.Web.Helpers;
using Xunit;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class NoIndexPathsTests
    {
        [Theory]
        [InlineData("/sponsorship/options/1189")]
        [InlineData("/Sponsorship/Options/1189")]
        [InlineData("/sponsor-options")]
        [InlineData("/sponsorship/search")]
        [InlineData("/sponsorship/lookup")]
        [InlineData("/sponsorship/main")]
        [InlineData("/main-sponsor")]
        [InlineData("/waitlist")]
        [InlineData("/sponsorship/waitlist")]
        [InlineData("/sponsoredlisting/selectduration")]
        [InlineData("/sponsoredlistinginvoice")]
        [InlineData("/sponsoredlistingoffers")]
        [InlineData("/submission/status/00000000-1111-2222-3333-444444444444")]
        [InlineData("/submission/pay/00000000-1111-2222-3333-444444444444")]
        [InlineData("/submission/preview/12")]
        public void Private_And_Checkout_Pages_Are_NoIndex(string path) => Assert.True(NoIndexPaths.Matches(path));

        [Theory]
        [InlineData("/")]
        [InlineData("/sponsorship")]
        [InlineData("/sponsorship/prices")]
        [InlineData("/sponsorship/pricing")]
        [InlineData("/sponsor-prices")]
        [InlineData("/current-sponsors")]
        [InlineData("/sponsors")]
        [InlineData("/video-sponsorship")]
        [InlineData("/site/xapo-bank")]
        [InlineData("/submit")]
        [InlineData("/waitlists-explained")]
        [InlineData(null)]
        public void Public_Pages_Stay_Indexable(string? path) => Assert.False(NoIndexPaths.Matches(path));
    }
}
