using DirectoryManager.Services.Implementations;
using Xunit;
using Kind = DirectoryManager.Services.Implementations.FoundedDateLookupService.LinkKind;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class FoundedDateLookupClassifyTests
    {
        [Theory]
        [InlineData("https://github.com/feather-wallet/feather", Kind.GitHub, "feather-wallet/feather")]
        [InlineData("https://github.com/monero-project/monero.git", Kind.GitHub, "monero-project/monero")]
        [InlineData("https://github.com/someone", Kind.GitHub, "someone")]
        [InlineData("https://bl4cksqu4re.github.io", Kind.GitHub, "bl4cksqu4re/bl4cksqu4re.github.io")]
        [InlineData("https://gitlab.com/group/project/-/tree/main", Kind.GitLab, "group/project")]
        [InlineData("https://codeberg.org/owner/repo", Kind.Codeberg, "owner/repo")]
        [InlineData("https://www.reddit.com/r/Monero/", Kind.Subreddit, "Monero")]
        [InlineData("https://t.me/somechannel", Kind.SharedPage, "t.me/somechannel")]
        [InlineData("https://www.instagram.com/cake.padel/", Kind.SharedPage, "instagram.com/cake.padel")]
        [InlineData("https://www.youtube.com/playlist?list=PLabc", Kind.SharedPage, "youtube.com/playlist?list=PLabc")]
        [InlineData("https://bitcointalk.org/index.php?topic=5567017", Kind.SharedPage, "bitcointalk.org/index.php?topic=5567017")]
        [InlineData("https://monero-bitcoin-fees.vercel.app", Kind.SharedPage, "monero-bitcoin-fees.vercel.app")]
        [InlineData("https://www.spar.ch", Kind.OwnDomain, "spar.ch")]
        [InlineData("https://clientarea.strike.bz/link.php?id=17", Kind.OwnDomain, "clientarea.strike.bz")]
        public void Classifies(string link, Kind kind, string key)
        {
            Assert.Equal((kind, key), FoundedDateLookupService.Classify(link));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("http://strikeh2klybqeftv4b2twqdaz77fzxypn4onabmcipai2ngwu3rjjid.onion/")]
        [InlineData("https://192.168.1.1/")]
        [InlineData("https://amzn.to/3FJx5rU")]
        [InlineData("https://en.wikipedia.org/wiki/Monero")]
        [InlineData("https://maps.app.goo.gl/pUwPKSjvDYLcvVLX7")]
        [InlineData("https://smp6.simplex.im/g#abc")]
        [InlineData("https://t.me")]
        [InlineData("ftp://example.com")]
        public void SkipsLinksThatSayNothingAboutTheBusiness(string? link)
        {
            Assert.Equal(Kind.Skip, FoundedDateLookupService.Classify(link).Kind);
        }
    }
}
