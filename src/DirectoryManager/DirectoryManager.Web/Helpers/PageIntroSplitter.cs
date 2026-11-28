namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Subcategory pages show only the first paragraph of their intro above the sponsor; the other
    /// paragraphs (cross-links to SwapRaven, guides, related sections) move below the listings, so the
    /// paying sponsor is near the top of the screen (owner, 2026-11-28: "too many links" above it).
    /// </summary>
    public static class PageIntroSplitter
    {
        /// <summary>Splits sanitized intro HTML after its first closing &lt;/p&gt;.</summary>
        /// <returns>(Lead, More); More is empty when there is only one block.</returns>
        public static (string Lead, string More) Split(string? html)
        {
            var s = (html ?? string.Empty).Trim();
            if (!s.StartsWith("<p", StringComparison.OrdinalIgnoreCase))
            {
                return (s, string.Empty);
            }

            var end = s.IndexOf("</p>", StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                return (s, string.Empty);
            }

            end += "</p>".Length;
            return (s.Substring(0, end), s.Substring(end).Trim());
        }
    }
}
