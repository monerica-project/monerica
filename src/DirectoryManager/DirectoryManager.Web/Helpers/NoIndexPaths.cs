namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Pages that must never show in search results: per-listing sponsorship checkout steps,
    /// waitlists, payment and invoice pages, and private submission pages. The public sales pages
    /// (/sponsorship, its prices, the current sponsors list) stay indexable. These pages get a
    /// "noindex" robots meta tag (the layout) and an X-Robots-Tag header (Program.cs); robots.txt
    /// must NOT block them, or search engines could never see the noindex.
    /// </summary>
    public static class NoIndexPaths
    {
        // Whole path segments: "/sponsorship/options" matches "/sponsorship/options/1189" but not "/sponsorship/optionsx".
        private static readonly string[] Segments =
        {
            "/sponsorship/options",
            "/sponsor-options",
            "/sponsorship/search",
            "/sponsorship/lookup",
            "/sponsorship/main",
            "/main-sponsor",
            "/sponsorship/waitlist",
            "/waitlist",
            "/sponsorship/pricing-trends-chart",
            "/sponsorship/pricing-history-chart",
            "/sponsoremails",
            "/sponsor-interest",
            "/submission/status",
            "/submission/pay",
            "/submission/preview",
        };

        // Plain prefixes: everything under the sponsored-listing checkout, invoice, offer and notification routes.
        private static readonly string[] Prefixes =
        {
            "/sponsoredlisting",
        };

        public static bool Matches(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            foreach (var p in Prefixes)
            {
                if (path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            foreach (var s in Segments)
            {
                if (path.StartsWith(s, StringComparison.OrdinalIgnoreCase)
                    && (path.Length == s.Length || path[s.Length] == '/'))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
