namespace DirectoryManager.Web.Helpers
{
    /// <summary>Which links the profile page repeats under "Additional Subcategories".</summary>
    public static class AdditionalSubcategoryLinks
    {
        /// <summary>
        /// The subcategory's own link when it has one that differs from every main listing link, else null.
        /// Scheme, www., case and a trailing slash do not make a link different; a #section does.
        /// </summary>
        public static string? OwnOrNull(string? own, params string?[] mainLinks)
        {
            if (string.IsNullOrWhiteSpace(own))
            {
                return null;
            }

            var link = own.Trim();
            return mainLinks.Any(main => IsSame(link, main)) ? null : link;
        }

        private static bool IsSame(string own, string? main) =>
            !string.IsNullOrWhiteSpace(main)
            && UrlHelper.SameLink(own, main)
            && string.Equals(Fragment(own), Fragment(main.Trim()), StringComparison.Ordinal);

        private static string Fragment(string url)
        {
            var i = url.IndexOf('#');
            return i < 0 ? string.Empty : url[(i + 1)..];
        }
    }
}
