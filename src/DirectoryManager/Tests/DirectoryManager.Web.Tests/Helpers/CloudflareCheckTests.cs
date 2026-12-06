using System.Net;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Web.Helpers;
using Xunit;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class CloudflareCheckTests
    {
        private static readonly DateTime D0 = new (2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

        [Theory]
        [InlineData("104.16.0.1", true)]
        [InlineData("104.27.255.255", true)]   // last address of 104.24.0.0/14
        [InlineData("104.28.0.0", false)]      // first address after it
        [InlineData("172.67.10.20", true)]
        [InlineData("188.114.97.3", true)]
        [InlineData("188.114.112.1", false)]   // just past 188.114.96.0/20
        [InlineData("8.8.8.8", false)]
        [InlineData("2606:4700:3036::6815:c8d", true)]
        [InlineData("2a06:98c7::1", true)]     // inside the /29
        [InlineData("2a06:98c8::1", false)]    // just past it
        [InlineData("2001:4860:4860::8888", false)]
        [InlineData("::ffff:104.16.0.1", true)]
        public void An_address_is_matched_against_the_published_ranges(string ip, bool expected)
        {
            Assert.Equal(expected, CloudflareNetwork.BuiltIn().Contains(IPAddress.Parse(ip)));
        }

        [Fact]
        public void A_fetched_list_is_used_only_when_every_line_is_a_range()
        {
            Assert.NotNull(CloudflareNetwork.Parse(CloudflareNetwork.BuiltInRanges.Append(string.Empty)));
            Assert.Null(CloudflareNetwork.Parse(new[] { "<html>blocked</html>" }));
            Assert.Null(CloudflareNetwork.Parse(CloudflareNetwork.BuiltInRanges.Append("0.0.0.0/0")));
            Assert.Null(CloudflareNetwork.Parse(new[] { "104.16.0.0/13" })); // far too short to be the real list
        }

        [Theory]
        [InlineData("https://Example.com/path?x=1", "example.com")]
        [InlineData("http://www.example.org.", "www.example.org")]
        [InlineData("http://abcdefghijklmnop.onion/", null)]
        [InlineData("http://example.i2p", null)]
        [InlineData("https://203.0.113.9/", null)]
        [InlineData("ftp://example.com", null)]
        [InlineData("not a link", null)]
        [InlineData(null, null)]
        public void Only_links_with_a_public_dns_name_are_looked_up(string? link, string? expected)
        {
            Assert.Equal(expected, CloudflareNetwork.PublicHost(link));
        }

        [Fact]
        public void History_shows_a_switch_but_not_the_first_answer()
        {
            var history = ListingHistoryBuilder.Build(
                1,
                "e1",
                null,
                new[]
                {
                    Snapshot(D0, CloudflareUsage.Unknown),            // listing added, never checked
                    Snapshot(D0.AddDays(1), CloudflareUsage.Yes),     // first answer: a baseline, not a change
                    Snapshot(D0.AddDays(2), CloudflareUsage.Unknown), // an old-style snapshot in between
                    Snapshot(D0.AddDays(8), CloudflareUsage.No),      // the site left Cloudflare
                },
                "Link 2",
                "Link 3");

            var changes = history.Revisions.Where(r => !r.IsCreation).SelectMany(r => r.Changes).ToList();
            var change = Assert.Single(changes);
            Assert.Equal("Cloudflare", change.Field);
            Assert.Equal("Yes", change.OldValue);
            Assert.Equal("No", change.NewValue);
        }

        private static DirectoryEntriesAudit Snapshot(DateTime at, CloudflareUsage cloudflare) => new ()
        {
            DirectoryEntryId = 1,
            Name = "e1",
            Link = "https://e1.example",
            DirectoryStatus = DirectoryStatus.Admitted,
            Cloudflare = cloudflare,
            CreateDate = at,
            UpdateDate = at,
        };
    }
}
