using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>
    /// What counts as "the same site". Normally that is the host. On a platform that hosts many
    /// unrelated projects (GitHub, GitLab, ...) it is the host plus the project's own path.
    /// </summary>
    public static class SiteKey
    {
        private static readonly string[] CodeHosts = { "github.com", "gitlab.com", "codeberg.org" };

        private static readonly string[] PagesHosts = { ".github.io", ".gitlab.io", ".codeberg.page" };

        // Never a listing's own site: social networks, app stores, media, forums and the like.
        private static readonly string[] NotASite =
        {
            "x.com", "twitter.com", "t.co", "youtube.com", "youtu.be", "reddit.com", "t.me", "telegram.me", "discord.gg", "discord.com",
            "facebook.com", "instagram.com", "linkedin.com", "medium.com", "substack.com", "wikipedia.org", "matrix.to",
            "apps.apple.com", "play.google.com", "tradingview.com", "gist.github.com", "themoneromoon.com", "coinmarketcap.com", "coingecko.com",
        };

        public static bool IsCodeHost(string? url) => CodeHosts.Contains(UrlNormalizer.Host(url));

        public static bool CanBeListed(string? url)
        {
            var host = UrlNormalizer.Host(url);
            return host.Contains('.', StringComparison.Ordinal)
                && !NotASite.Any(n => host == n || host.EndsWith("." + n, StringComparison.Ordinal))
                && (!IsCodeHost(url) || Of(url).Count(c => c == '/') == 2);
        }

        public static string Of(string? url)
        {
            var full = UrlNormalizer.Normalize(url);
            var parts = full.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return string.Empty;
            }

            var keep = CodeHosts.Contains(parts[0]) ? 3 : IsPagesHost(parts[0]) ? 2 : 1;
            return string.Join('/', parts.Take(keep));
        }

        /// <summary>The address to list: the site's front page, or the project's own page on a shared platform.</summary>
        public static string Root(string url)
        {
            var uri = new Uri(url);
            var origin = uri.GetLeftPart(UriPartial.Authority) + "/";
            var host = UrlNormalizer.Host(url);
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (CodeHosts.Contains(host))
            {
                return origin + string.Join('/', segments.Take(2));
            }

            return IsPagesHost(host) && segments.Length > 0 ? origin + segments[0] + "/" : origin;
        }

        private static bool IsPagesHost(string host) => PagesHosts.Any(p => host.EndsWith(p, StringComparison.Ordinal));
    }
}
