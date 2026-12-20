using DirectoryManager.SubmissionReviewer.Fetching;
using DirectoryManager.SubmissionReviewer.Review;
using DirectoryManager.SubmissionReviewer.Text;
using Xunit;

namespace DirectoryManager.SubmissionReviewer.Tests
{
    // Owner request 2026-12-19: a submitted onion must be one the site itself publishes
    // (page, meta tag or Onion-Location header).
    public class OnionScanTests
    {
        private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaad";
        private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbd";

        private static FetchResult Page(string? html, string? header = null, string url = "https://shop.example/") =>
            new(url, true, 200, html, null, new Uri(url)) { OnionLocation = header };

        [Fact]
        public void Confirmed_ByHeader_MetaTag_OrPageContent()
        {
            var links = new[] { "https://shop.example", $"http://{A}.onion/" };
            Assert.Equal(OnionCheckState.Confirmed, OnionScan.Check(links, new[] { Page("<p>hi</p>", $"http://{A}.onion/") }).State);
            Assert.Contains("Onion-Location header", OnionScan.Check(links, new[] { Page("<p>hi</p>", $"http://{A}.onion/") }).Lines[0]);

            var meta = OnionScan.Check(links, new[] { Page($"<head><meta content='http://{A}.onion/' http-equiv=\"Onion-Location\"></head>") });
            Assert.Equal(OnionCheckState.Confirmed, meta.State);
            Assert.Contains("onion-location meta tag", meta.Lines[0]);

            var body = OnionScan.Check(links, new[] { Page($"<footer><a href=\"http://www.{A.ToUpperInvariant()}.onion/x\">Tor</a></footer>") });
            Assert.Equal(OnionCheckState.Confirmed, body.State);
            Assert.Contains("page content", body.Lines[0]);
        }

        [Fact]
        public void Mismatch_WhenTheSitePublishesAnotherOnion()
        {
            var r = OnionScan.Check(new[] { "https://shop.example", $"http://{A}.onion" }, new[] { Page($"<a href=\"http://{B}.onion\">Tor</a>") });
            Assert.Equal(OnionCheckState.Mismatch, r.State);
            Assert.Contains("MISMATCH", r.Lines[0]);
            Assert.Contains(B, r.Lines[0]);
        }

        [Fact]
        public void NotFound_Unreadable_OnionOnly_AndNoOnion()
        {
            var links = new[] { "https://shop.example", $"http://{A}.onion" };
            Assert.Equal(OnionCheckState.NotFound, OnionScan.Check(links, new[] { Page("<p>nothing here</p>") }).State);
            Assert.Equal(OnionCheckState.Unreadable, OnionScan.Check(links, new[] { Page(null) }).State);

            // An onion page naming itself is not evidence, and there is no clearnet site to check.
            var onionOnly = OnionScan.Check(new[] { $"http://{A}.onion" }, new[] { Page($"<p>{A}.onion</p>", null, $"http://{A}.onion/") });
            Assert.Equal(OnionCheckState.OnionOnly, onionOnly.State);

            Assert.Equal(OnionCheckState.NoOnion, OnionScan.Check(new[] { "https://shop.example" }, new[] { Page("<p>hi</p>") }).State);
            Assert.Empty(OnionScan.Check(new[] { "https://shop.example" }, new[] { Page("<p>hi</p>") }).Lines);
        }

        [Fact]
        public void SiteOnionNotSubmitted_IsReported()
        {
            var r = OnionScan.Check(new[] { "https://shop.example" }, new[] { Page("<p>hi</p>", $"http://{B}.onion/") });
            Assert.Equal(OnionCheckState.SiteHasOnionNotSubmitted, r.State);
            Assert.Contains(B + ".onion", r.Lines[0]);
        }

        [Fact]
        public void ShortOrLookalikeHosts_AreIgnored()
        {
            Assert.Empty(OnionScan.Keys("see abcdefghijklmnop.onion and example.onion.link and " + A + "x.onion"));
            Assert.Null(OnionScan.MetaOnionLocation("<meta name=\"description\" content=\"x\">"));
        }

        [Fact]
        public void Dossier_HasOnionSection_AndPromptUsesIt()
        {
            var s = new DirectoryManager.Data.Models.Submission { SubmissionId = 1, Name = "shop", Link = "https://shop.example", Description = "A shop." };
            var with = SubmissionDossierBuilder.Build(s, null, Page("<p>ok</p>"), null, null, Array.Empty<ExistingListing>(), onionCheck: new[] { "CONFIRMED: submitted onion x.onion is published by the site." });
            Assert.Contains("## Onion address check", with);
            Assert.Contains("CONFIRMED: submitted onion", with);
            Assert.Contains("(no onion address in the submission", SubmissionDossierBuilder.Build(s, null, Page("<p>ok</p>"), null, null, Array.Empty<ExistingListing>()));
            var p = ClaudeReviewService.SystemPrompt(new ReviewContext(new[] { "Shopping > Gifts" }, Array.Empty<string>(), Array.Empty<string>()));
            Assert.Contains("\"Onion address check\" section", p);
            Assert.Contains("Onion address is not published on the site", p);
        }
    }
}
