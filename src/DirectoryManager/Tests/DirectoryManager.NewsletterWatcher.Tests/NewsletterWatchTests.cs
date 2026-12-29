using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.NewsletterWatcher.Watch;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DirectoryManager.NewsletterWatcher.Tests
{
    public class NewsletterWatchTests
    {
        private const string Html = "<p><a href=\"https://newshop.test/\"><strong>New Shop</strong></a> sells coffee. <a href=\"https://newshop.test/pay-xmr\">Check it out</a>.</p>"
            + "<p><a href=\"https://docs.oldwallet.test/notes\">Old Wallet v2</a> is out.</p>"
            + "<p><a href=\"https://github.com/dev/coolapp\">Cool App</a> &amp; <a href=\"https://github.com/dev/rejected\">Rejected App</a></p>"
            + "<p><a href=\"https://x.com/someone/status/1\">a post</a><a href=\"https://substackcdn.com/image/1.png\"><img src=\"x\"></a></p>";

        private static readonly DateTime AfterStart = new(2027, 1, 10, 6, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void Feed_KeepsCompleteIssues_WhenTheDownloadIsCutOff()
        {
            static string Item(int n) => $"<item><title><![CDATA[Issue {n}]]></title><description>d</description><link>https://news.test/p/issue-{n}</link><guid>g</guid><pubDate>Tue, 29 Dec 2026 06:21:33 GMT</pubDate><content:encoded><![CDATA[<p>Hello {n}</p>]]></content:encoded></item>";
            var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><rss xmlns:content=\"http://purl.org/rss/1.0/modules/content/\" version=\"2.0\"><channel><title>News</title><link>https://news.test</link><image><title>i</title><link>https://img.test</link></image>"
                + Item(93) + Item(92) + Item(91)[..^60];

            var issues = NewsletterFeed.Parse(xml);

            Assert.Equal(new[] { "Issue 93", "Issue 92" }, issues.Select(i => i.Title));
            Assert.Equal("https://news.test/p/issue-93", issues[0].Link);
            Assert.Equal("<p>Hello 93</p>", issues[0].Html);
            Assert.Equal(new DateTime(2026, 12, 29, 6, 21, 33, DateTimeKind.Utc), issues[0].PublishedUtc);
        }

        [Fact]
        public void IssueText_KeepsLinksNextToTheirWords_AndDropsImages()
        {
            var text = IssueText.ToText(Html, 10000);
            Assert.Contains("New Shop [https://newshop.test/] sells coffee.", text);
            Assert.Contains("Cool App [https://github.com/dev/coolapp] & Rejected App", text);
            Assert.DoesNotContain("substackcdn", text);
            Assert.DoesNotContain(IssueText.Links(Html), l => l.Contains("substackcdn"));
        }

        [Theory]
        [InlineData("https://www.Shop.test/a/b?x=1", "shop.test", "https://www.shop.test/")]
        [InlineData("https://github.com/Dev/App/releases/tag/v1", "github.com/dev/app", "https://github.com/Dev/App")]
        [InlineData("https://dev.github.io/App/zh/", "dev.github.io/app", "https://dev.github.io/App/")]
        public void SiteKey_IsTheHost_OrTheProjectOnASharedPlatform(string url, string key, string root)
        {
            Assert.Equal(key, SiteKey.Of(url));
            Assert.Equal(root, SiteKey.Root(url));
            Assert.True(SiteKey.CanBeListed(url));
        }

        [Theory]
        [InlineData("https://x.com/someone")]
        [InlineData("https://www.youtube.com/watch?v=1")]
        [InlineData("https://gist.github.com/dev/abc")]
        [InlineData("https://github.com/dev")]
        public void SiteKey_SocialMediaAndProfiles_AreNotListable(string url) => Assert.False(SiteKey.CanBeListed(url));

        [Fact]
        public async Task NewIssue_SubmitsOnlyNewProjects_AndIsReadOnce()
        {
            using var db = NewContext();
            await SeedAsync(db);
            var ai = new FakeAi(Answer(
                ("New Shop", "https://newshop.test/", "https://newshop.test/pay-xmr"),
                ("New Shop", "https://newshop.test/pay-xmr", string.Empty),
                ("Old Wallet", "https://docs.oldwallet.test/notes", string.Empty),
                ("Cool App", "https://github.com/dev/coolapp", string.Empty),
                ("Rejected App", "https://github.com/dev/rejected", string.Empty),
                ("Second Thoughts", "https://github.com/dev/other", string.Empty),
                ("Invented", "https://not-in-the-issue.test/", string.Empty)));

            var totals = await Runner(db, ai, Issue(93, AfterStart), Issue(92, new DateTime(2026, 12, 29, 6, 21, 0, DateTimeKind.Utc))).RunAsync(default);

            Assert.False(totals.Failed);
            Assert.Equal(1, ai.Calls);
            Assert.Equal(2, totals.Submitted);
            Assert.Equal(5, totals.Skipped);
            var added = await db.Submissions.Where(s => s.SubmissionStatus == SubmissionStatus.Pending).OrderBy(s => s.SubmissionId).ToListAsync();
            Assert.Equal(new[] { "New Shop", "Cool App" }, added.Select(s => s.Name));
            Assert.Equal("https://newshop.test/", added[0].Link);
            Assert.Equal("https://newshop.test/pay-xmr", added[0].ProofLink);
            Assert.Equal("https://github.com/dev/coolapp", added[1].SourceCodeLink);
            Assert.All(added, s => Assert.True(LinkOnlySubmission.IsLinkOnly(s)));
            Assert.Contains("Issue 93", added[0].NoteToAdmin);

            // The AI was told about the wallet that is already listed.
            Assert.Contains("- Old Wallet: https://oldwallet.test", ai.LastRequest);

            // The next run has nothing to do.
            var again = await Runner(db, ai, Issue(93, AfterStart)).RunAsync(default);
            Assert.Equal(0, again.Issues);
            Assert.Equal(1, ai.Calls);
        }

        [Fact]
        public async Task FailedCall_IsTriedAgain_ThenGivenUp()
        {
            using var db = NewContext();
            var ai = new FakeAi(null);
            for (var i = 0; i < 5; i++)
            {
                Assert.True((await Runner(db, ai, Issue(93, AfterStart)).RunAsync(default)).Failed);
            }

            Assert.Equal(0, (await Runner(db, ai, Issue(93, AfterStart)).RunAsync(default)).Issues);
            Assert.Equal(5, ai.Calls);
            Assert.Equal(0, await db.Submissions.CountAsync());
        }

        [Fact]
        public async Task DryRun_SavesNothing()
        {
            using var db = NewContext();
            var ai = new FakeAi(Answer(("New Shop", "https://newshop.test/", string.Empty)));
            var runner = new NewsletterRunner(db, new FakeFeed(Issue(91, DateTime.UnixEpoch)), ai, new NewsletterOptions { DryRun = true, OnlyIssue = "issue-91" });

            Assert.Equal(1, (await runner.RunAsync(default)).Submitted);
            Assert.Equal(0, await db.Submissions.CountAsync());
            Assert.Equal(0, await db.AiCallLogs.CountAsync());
        }

        [Fact]
        public async Task DryRunOfAnOldIssue_IgnoresWhatWasAddedAfterIt()
        {
            using var db = NewContext();
            await SeedAsync(db);
            var answer = Answer(("Old Wallet", "https://docs.oldwallet.test/notes", string.Empty), ("Rejected App", "https://github.com/dev/rejected", string.Empty));
            async Task<int> Submitted(DateTime published) =>
                (await new NewsletterRunner(db, new FakeFeed(Issue(91, published)), new FakeAi(answer), new NewsletterOptions { DryRun = true, OnlyIssue = "issue-91" }).RunAsync(default)).Submitted;

            Assert.Equal(2, await Submitted(DateTime.UtcNow.AddYears(-1)));
            Assert.Equal(0, await Submitted(DateTime.UtcNow.AddMinutes(1)));
        }

        [Fact]
        public async Task EmptyFeed_CountsAsAFailure()
        {
            using var db = NewContext();
            Assert.True((await Runner(db, new FakeAi(null)).RunAsync(default)).Failed);
        }

        private static NewsletterIssue Issue(int n, DateTime published) => new($"Issue {n}", $"https://news.test/p/issue-{n}", published, Html);

        private static NewsletterRunner Runner(ApplicationDbContext db, FakeAi ai, params NewsletterIssue[] issues) =>
            new(db, new FakeFeed(issues), ai, new NewsletterOptions());

        private static string Answer(params (string Name, string Url, string Proof)[] picks) =>
            System.Text.Json.JsonSerializer.Serialize(new { projects = picks.Select(p => new { name = p.Name, url = p.Url, proof_url = p.Proof, source_code_url = string.Empty, reason = "It is new.", include = p.Name != "Second Thoughts" }) });

        private static async Task SeedAsync(ApplicationDbContext db)
        {
            db.DirectoryEntries.Add(new DirectoryEntry { Name = "Old Wallet", Link = "https://oldwallet.test", DirectoryStatus = DirectoryStatus.Admitted, DirectoryEntryKey = "old-wallet" });
            db.Submissions.Add(new Submission { Name = "Rejected App", Link = "https://github.com/dev/rejected", SubmissionStatus = SubmissionStatus.Rejected });
            await db.SaveChangesAsync();
        }

        private static ApplicationDbContext NewContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private sealed class FakeFeed(params NewsletterIssue[] issues) : INewsletterFeed
        {
            public Task<IReadOnlyList<NewsletterIssue>> ReadAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<NewsletterIssue>>(issues);
        }

        private sealed class FakeAi(string? json) : IClaudeIssueService
        {
            public int Calls { get; private set; }

            public string LastRequest { get; private set; } = string.Empty;

            public Task<IssueAiResult> FindProjectsAsync(string userText, CancellationToken ct)
            {
                this.Calls++;
                this.LastRequest = userText;
                return Task.FromResult(new IssueAiResult(json, "fake", 1, 1, json == null ? "down" : null));
            }
        }
    }
}
