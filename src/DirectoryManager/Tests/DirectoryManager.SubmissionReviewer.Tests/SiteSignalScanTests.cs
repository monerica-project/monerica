using DirectoryManager.SubmissionReviewer.Text;
using Xunit;

namespace DirectoryManager.SubmissionReviewer.Tests
{
    public class SiteSignalScanTests
    {
        private static readonly Uri Page = new Uri("https://swapdusk.com/");

        // Shape of SwapDusk's footer (submission 9403): API docs + terms links, "No KYC" in the hero.
        private const string Html = """
            <html><body>
            <h1>Swap crypto, no account, no KYC.</h1>
            <p>Swap any coin for any other. No account, no KYC, no registration. See every fee before you send.</p>
            <footer><a href="/api-docs/">API docs</a> <a href="terms.html">Terms</a>
            <a href="/swap/monero-xmr/">Monero</a> <a href="https://t.me/x">Telegram</a> <a href="/apiary-honey">Honey</a></footer>
            </body></html>
            """;

        private const string Terms = """
            <html><body><h1>Terms</h1><p>We don't hold accounts or balances for you.
            We may hold or refuse transactions linked to fraud, theft or sanctions. Refunds go to your refund address.</p></body></html>
            """;

        [Fact]
        public void ApiLinks_FindsApiDocs_NotLookalikes()
        {
            var links = SiteSignalScan.ApiLinks(Html, Page);
            Assert.Equal(new[] { "API docs (https://swapdusk.com/api-docs/)" }, links);
        }

        [Fact]
        public void LegalPages_SubmittedLink2First_ThenTermsLinks_Deduped()
        {
            var pages = SiteSignalScan.LegalPages(Html, Page, new[] { "https://swapdusk.com/terms.html", null });
            Assert.Equal(new[] { "https://swapdusk.com/terms.html" }, pages);
        }

        [Fact]
        public void LegalPages_IgnoresOtherDomains()
        {
            var pages = SiteSignalScan.LegalPages(Html, Page, new[] { "https://other.example/terms" });
            Assert.DoesNotContain(pages, p => p.Contains("other.example"));
        }

        [Fact]
        public void CompanyStatements_FindTheFooterCompanyAndAddress()
        {
            const string footer = "<html><body><h1>NVMe VPS</h1><p>VPS France VPS Germany VPS Canada VPS Hong Kong</p>" +
                "<footer>&copy; 2026 INFRAWIRE. All rights reserved. 9581-5312 Qu&eacute;bec inc. &middot; NEQ 1182823154 &middot; " +
                "1700-2001 boul. Robert-Bourassa, Montr&eacute;al (Qu&eacute;bec) H3A 2A6, Canada <a href=\"/legal\">Legal notice</a></footer></body></html>";
            var found = SiteSignalScan.CompanyStatements(footer);
            Assert.Contains(found, s => s.Contains("Montréal") && s.Contains("Canada"));
        }

        [Fact]
        public void CompanyStatements_FindGoverningLaw_AndIgnorePlainSalesText()
        {
            Assert.Contains(
                SiteSignalScan.CompanyStatements("<p>These terms are governed by the laws of Estonia.</p>"),
                s => s.Contains("Estonia"));
            Assert.Empty(SiteSignalScan.CompanyStatements("<p>Fast swaps with servers in Germany and Canada. No account needed.</p>"));
        }

        [Fact]
        public void KycSentences_FindsNoKycAndHoldClause()
        {
            Assert.Contains(SiteSignalScan.KycSentences(Html), s => s.Contains("no KYC"));
            var terms = SiteSignalScan.KycSentences(Terms);
            Assert.Contains(terms, s => s.Contains("hold or refuse transactions"));
            Assert.DoesNotContain(terms, s => s.Contains("Refunds go"));
        }
    }
}
