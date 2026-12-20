using System.Text.RegularExpressions;
using DirectoryManager.SubmissionReviewer.Fetching;

namespace DirectoryManager.SubmissionReviewer.Text
{
    /// <summary>
    /// Checks a submitted .onion address against what the site's own clearnet pages publish:
    /// the Onion-Location response header, an onion-location meta tag, or the address anywhere
    /// in the page. An onion the site itself publishes is the site's own; one it does not could
    /// be a phishing mirror.
    /// </summary>
    public static class OnionScan
    {
        // A v3 onion host: 56 base32 characters. Subdomains in front are allowed.
        private static readonly Regex OnionHost = new(@"(?<![a-z2-7])([a-z2-7]{56})\.onion\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MetaTag = new(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ContentAttr = new(@"\bcontent\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The 56-character onion keys named in the text, lower case, in order, no repeats.</summary>
        public static IReadOnlyList<string> Keys(string? text)
        {
            var keys = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return keys;
            }

            foreach (Match m in OnionHost.Matches(text))
            {
                var key = m.Groups[1].Value.ToLowerInvariant();
                if (!keys.Contains(key))
                {
                    keys.Add(key);
                }
            }

            return keys;
        }

        /// <summary>The content of the page's onion-location meta tag, if it has one.</summary>
        public static string? MetaOnionLocation(string? html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return null;
            }

            foreach (Match tag in MetaTag.Matches(html))
            {
                if (!Regex.IsMatch(tag.Value, @"\bhttp-equiv\s*=\s*[""']?onion-location\b", RegexOptions.IgnoreCase))
                {
                    continue;
                }

                var c = ContentAttr.Match(tag.Value);
                if (c.Success)
                {
                    return (c.Groups[1].Success ? c.Groups[1].Value : c.Groups[2].Success ? c.Groups[2].Value : c.Groups[3].Value).Trim();
                }
            }

            return null;
        }

        /// <summary>
        /// Dossier lines for the onion check. <paramref name="submittedLinks"/> are every link the
        /// submitter gave; <paramref name="pages"/> are the fetched pages. Only clearnet pages count
        /// as evidence: an onion page naming itself proves nothing.
        /// </summary>
        public static OnionCheck Check(IEnumerable<string?> submittedLinks, IEnumerable<FetchResult?> pages)
        {
            var links = submittedLinks.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!).ToList();
            var submitted = links.Where(UrlNormalizer.IsOnion).SelectMany(Keys).Distinct().ToList();
            var hasClearnetLink = links.Any(l => !UrlNormalizer.IsOnion(l));

            var published = new List<(string Key, string Where)>();
            var readable = 0;
            foreach (var page in pages)
            {
                if (page == null || UrlNormalizer.IsOnion(page.FinalUri?.ToString() ?? page.Url))
                {
                    continue;
                }

                var url = page.FinalUri?.ToString() ?? page.Url;
                foreach (var key in Keys(page.OnionLocation))
                {
                    published.Add((key, $"Onion-Location header of {url}"));
                }

                if (page.Html == null)
                {
                    continue;
                }

                readable++;
                foreach (var key in Keys(MetaOnionLocation(page.Html)))
                {
                    published.Add((key, $"onion-location meta tag on {url}"));
                }

                foreach (var key in Keys(page.Html))
                {
                    published.Add((key, $"page content of {url}"));
                }
            }

            var lines = new List<string>();
            var state = OnionCheckState.NoOnion;
            if (submitted.Count == 0)
            {
                var first = published.Select(p => p.Key).Distinct().Take(2).ToList();
                foreach (var key in first)
                {
                    lines.Add($"The submission has no onion address, but the site publishes one: {key}.onion ({published.First(p => p.Key == key).Where}).");
                }

                state = first.Count > 0 ? OnionCheckState.SiteHasOnionNotSubmitted : OnionCheckState.NoOnion;
                return new OnionCheck(state, lines);
            }

            var allConfirmed = true;
            foreach (var key in submitted)
            {
                var hits = published.Where(p => p.Key == key).Select(p => p.Where).Distinct().ToList();
                if (hits.Count > 0)
                {
                    lines.Add($"CONFIRMED: submitted onion {key}.onion is published by the site: {string.Join("; ", hits.Take(3))}.");
                }
                else
                {
                    allConfirmed = false;
                }
            }

            if (allConfirmed)
            {
                return new OnionCheck(OnionCheckState.Confirmed, lines);
            }

            var others = published.Select(p => p.Key).Where(k => !submitted.Contains(k)).Distinct().Take(3).ToList();
            var missing = submitted.Where(k => published.All(p => p.Key != k)).ToList();
            if (others.Count > 0)
            {
                state = OnionCheckState.Mismatch;
                lines.Add($"MISMATCH: submitted onion {string.Join(", ", missing.Select(k => k + ".onion"))} is NOT on the site, which publishes a different one: {string.Join(", ", others.Select(k => k + ".onion (" + published.First(p => p.Key == k).Where + ")"))}.");
            }
            else if (!hasClearnetLink)
            {
                state = OnionCheckState.OnionOnly;
                lines.Add("Onion-only submission: there is no clearnet site to check the onion address against.");
            }
            else if (readable == 0)
            {
                state = OnionCheckState.Unreadable;
                lines.Add($"NOT CHECKED: the clearnet pages could not be read, so submitted onion {string.Join(", ", missing.Select(k => k + ".onion"))} could not be looked for.");
            }
            else
            {
                state = OnionCheckState.NotFound;
                lines.Add($"NOT FOUND: submitted onion {string.Join(", ", missing.Select(k => k + ".onion"))} is not in the Onion-Location header, an onion-location meta tag or the content of the {readable} clearnet page(s) read.");
            }

            return new OnionCheck(state, lines);
        }
    }
}
