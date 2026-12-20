using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;

namespace DirectoryManager.Utilities.Validation
{
    public static class HtmlValidation
    {
        // Matches typical HTML tags: <b>, </div>, <a href="...">, <img ... />, etc.
        // Case-insensitive, culture invariant, compiled.
        private static readonly Regex HtmlTagRegex =
            new Regex(
                @"<\s*/?\s*[a-z][a-z0-9]*\b[^>]*>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        // The start of a tag, closed or not: "<b", "</div", "<img src=x onerror=...", "<!--", "<?xml".
        // Stricter than HtmlTagRegex (no closing ">" needed); for plain-text fields such as reviews.
        private static readonly Regex HtmlTagStartRegex =
            new Regex(
                @"<\s*(?:[a-z]|/\s*[a-z]|!|\?)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// True when the text holds a complete HTML tag or only the start of one (an unclosed
        /// fragment such as "&lt;img src=x onerror=..."), HTML-encoded variants included. Plain
        /// comparisons such as "fees &lt; 1%" or "&lt;3" are not matched.
        /// </summary>
        /// <returns>True when a tag or the start of a tag is present.</returns>
        public static bool ContainsHtmlTagOrFragment(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            return HtmlTagStartRegex.IsMatch(MultiDecode(input, 3));
        }

        /// <summary>
        /// Checks a raw string for the presence of an HTML tag (including HTML-encoded variants).
        /// </summary>
        /// <returns></returns>
        public static bool ContainsHtmlTag(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            // Decode up to 3 times to handle double-encoded content (e.g., &amp;lt;b&amp;gt;)
            string decoded = MultiDecode(input, 3);

            return HtmlTagRegex.IsMatch(decoded);
        }

        /// <summary>
        /// Checks an object. If it's a string, checks the string. Otherwise scans all public string properties.
        /// Also walks simple IEnumerable collections.
        /// </summary>
        /// <returns></returns>
        public static bool ContainsHtmlTag(object? obj)
        {
            if (obj is null)
            {
                return false;
            }

            if (obj is string s)
            {
                return ContainsHtmlTag(s);
            }

            // If the object is a collection, scan elements
            if (obj is IEnumerable enumerable && obj is not string)
            {
                foreach (var item in enumerable)
                {
                    if (ContainsHtmlTag(item))
                    {
                        return true;
                    }
                }
            }

            // Scan public instance string properties
            var props = obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public);
            foreach (var prop in props)
            {
                if (prop.PropertyType == typeof(string))
                {
                    var value = prop.GetValue(obj) as string;
                    if (ContainsHtmlTag(value))
                    {
                        return true;
                    }
                }
                else if (typeof(IEnumerable<string>).IsAssignableFrom(prop.PropertyType))
                {
                    if (prop.GetValue(obj) is IEnumerable<string> strings)
                    {
                        foreach (var str in strings)
                        {
                            if (ContainsHtmlTag(str))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static string MultiDecode(string input, int times)
        {
            string current = input;
            for (int i = 0; i < times; i++)
            {
                string decoded = System.Net.WebUtility.HtmlDecode(current);
                if (decoded == current)
                {
                    break;
                }

                current = decoded;
            }

            return current;
        }
    }
}