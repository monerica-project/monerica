using System.Net;
using System.Text.RegularExpressions;

namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>Turns an issue's HTML into plain text that keeps each link next to its words.</summary>
    public static class IssueText
    {
        private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
        private static readonly Regex Drop = new(@"<(script|style|svg|button|form|picture|noscript)\b[^>]*>.*?</\1\s*>", Opts, Timeout);
        private static readonly Regex Anchor = new("<a\\b[^>]*?\\bhref\\s*=\\s*[\"'](?<url>[^\"']+)[\"'][^>]*>(?<text>.*?)</a\\s*>", Opts, Timeout);
        private static readonly Regex Block = new(@"<\s*/?\s*(p|div|li|ul|ol|br|h[1-6]|tr|blockquote|figure|hr)\b[^>]*>", Opts, Timeout);
        private static readonly Regex Tag = new(@"<[^>]+>", Opts, Timeout);
        private static readonly Regex Spaces = new(@"[ \t\u00a0]+", Opts, Timeout);

        public static string ToText(string html, int maxChars)
        {
            var text = Drop.Replace(html, " ");
            text = Anchor.Replace(text, m =>
            {
                var words = Tag.Replace(m.Groups["text"].Value, " ").Trim();
                var url = WebUtility.HtmlDecode(m.Groups["url"].Value).Trim();
                return words.Length == 0 || !IsWeb(url) || IsImage(url) ? words : $"{words} [{WebUtility.HtmlEncode(url)}]";
            });
            text = WebUtility.HtmlDecode(Tag.Replace(Block.Replace(text, "\n"), " "));
            var lines = text.Split('\n').Select(l => Spaces.Replace(l, " ").Trim()).Where(l => l.Length > 1);
            text = string.Join("\n", lines);
            return text.Length <= maxChars ? text : text[..maxChars];
        }

        /// <summary>Every web address the issue links to.</summary>
        public static IReadOnlyList<string> Links(string html) =>
            Anchor.Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["url"].Value).Trim())
                .Where(u => IsWeb(u) && !IsImage(u)).Distinct(StringComparer.Ordinal).ToList();

        private static bool IsWeb(string url) =>
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        private static bool IsImage(string url) => url.Contains("substackcdn.com/", StringComparison.OrdinalIgnoreCase);
    }
}
