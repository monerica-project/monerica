using DirectoryManager.DisplayFormatting.Helpers;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Cleans the admin text boxes that are rendered as HTML (category and subcategory
    /// Description, Note and Page Details) before they are stored.
    ///
    /// These fields are already sanitized every time they are displayed; cleaning on save as
    /// well means the database never holds a script, an event handler or a javascript: link,
    /// so no other reader of the column (feeds, exports, a future view) can be caught out.
    /// </summary>
    public static class AdminHtmlInput
    {
        /// <summary>
        /// Trims the text. When it contains markup, keeps only the allowed formatting tags
        /// (the same allowlist used for display). Plain text is stored as typed.
        /// </summary>
        /// <returns>The cleaned text, or null when nothing is left.</returns>
        public static string? Clean(string? input)
        {
            var text = input?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            // No "<" means no tag can be present, so there is nothing to strip, and plain
            // text (for example "Buy & sell") is left exactly as the admin wrote it.
            if (!text.Contains('<'))
            {
                return text;
            }

            return ContentSanitizer.Sanitize(text).Trim();
        }
    }
}
