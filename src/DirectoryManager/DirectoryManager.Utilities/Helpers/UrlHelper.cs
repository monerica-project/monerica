using System.Text.RegularExpressions;

namespace DirectoryManager.Web.Helpers
{
    public class UrlHelper
    {
        // %XX escapes for ASCII characters that carry URL meaning (or are % / \\ themselves).
        private static readonly Regex EscapedStructureRegex = new(
            @"%(?:2[0-9A-Fa-f]|3[A-Fa-f]|40|5[BbCcDd]|7[CcEe])",
            RegexOptions.Compiled,
            TimeSpan.FromMilliseconds(250));

        /// <summary>
        /// Storage form of a URL typed into a form: non-ASCII characters in the path, query or
        /// fragment (e.g. Russian text shown decoded by <see cref="ToDisplayUrl"/> on an edit
        /// page) are percent-encoded again as UTF-8, so saving an unchanged form stores exactly
        /// what was there before. Plain-ASCII input (including existing %XX escapes) is returned
        /// unchanged; so is anything that isn't an absolute URL.
        /// </summary>
        public static string ToStoredUrl(string? url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return url ?? string.Empty;
            }

            var hasNonAscii = false;
            foreach (var ch in url)
            {
                if (ch > 127)
                {
                    hasNonAscii = true;
                    break;
                }
            }

            if (!hasNonAscii)
            {
                return url;
            }

            var sb = new System.Text.StringBuilder(url.Length * 2);
            foreach (var ch in url)
            {
                if (ch <= 127)
                {
                    sb.Append(ch);
                }
                else
                {
                    foreach (var b in System.Text.Encoding.UTF8.GetBytes(ch.ToString()))
                    {
                        sb.Append('%').Append(b.ToString("X2"));
                    }
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Human-readable form of a URL for link TEXT: percent-escapes are decoded so
        /// "%D0%BA%D1%80" shows as "кр". The href itself should keep the original (encoded)
        /// URL. Returns the input unchanged if it isn't valid escaped UTF-8 or if decoding would
        /// reveal control, invisible or text-direction characters (which can disguise a link).
        /// </summary>
        public static string ToDisplayUrl(string? url)
        {
            if (string.IsNullOrEmpty(url) || !url.Contains('%'))
            {
                return url ?? string.Empty;
            }

            // Never decode an escape that hides URL structure (/ ? # @ : etc.): decoded text like
            // "paypal.com%2Flogin@evil.com" would DISPLAY one host while linking to another.
            if (EscapedStructureRegex.IsMatch(url))
            {
                return url;
            }

            string decoded;
            try
            {
                decoded = Uri.UnescapeDataString(url);
            }
            catch (UriFormatException)
            {
                return url;
            }

            foreach (var ch in decoded)
            {
                var cat = char.GetUnicodeCategory(ch);
                if (char.IsControl(ch)
                    || char.IsWhiteSpace(ch)
                    || ch == '\uFFFD' // invalid UTF-8 became a replacement char
                    || cat == System.Globalization.UnicodeCategory.Format // bidi overrides, zero-width chars
                    || cat == System.Globalization.UnicodeCategory.LineSeparator
                    || cat == System.Globalization.UnicodeCategory.ParagraphSeparator)
                {
                    return url;
                }
            }

            return decoded;
        }

        private static readonly Regex TorRegex =
            new Regex(
                @"^http[s]?://[a-z2-7]{16}\.onion(/.*)?$",
                RegexOptions.Compiled |
                RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(250));

        // Free-text fields are a few hundred characters at most; never run the pattern over
        // an arbitrarily large body (it backtracks badly on long hyphenated input).
        private const int MaxUrlScanLength = 5000;

        // Detects an actual link embedded in free text: an explicit scheme (http/https/ftp),
        // a "www." prefix, or a bare domain with a common TLD that is FOLLOWED BY A PATH
        // (e.g. "example.com/page"). The trailing "/..." requirement is deliberate: it stops
        // ordinary product names written in prose — "addy.io", "Proton.me", "Private.Storage" —
        // from being mis-flagged as links, while still catching pasted clickable URLs.
        private static readonly Regex UrlInTextRegex =
            new Regex(
                @"(?:https?://|ftp://|www\.)\S+" +
                @"|\b[a-z0-9][a-z0-9\-]*\.(?:com|net|org|io|co|xyz|info|me|biz|app|dev|site|online|tech|live|link|money|cash|exchange|finance|market|store|shop|page|gg|to|cc|ru|de|uk|nl|eu|onion|i2p)/\S*",
                RegexOptions.Compiled |
                RegexOptions.IgnoreCase);

        public static bool IsValidUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            // Check if it's a valid .onion link
            if (TorRegex.IsMatch(url))
            {
                return true;
            }

            // Check if it's a valid regular URL
            return Uri.TryCreate(url, UriKind.Absolute, out var uriResult)
                   && (uriResult.Scheme == Uri.UriSchemeHttp || uriResult.Scheme == Uri.UriSchemeHttps);
        }

        /// <summary>True when the URL's host is a Tor hidden service (ends in .onion).</summary>
        /// <returns>True for a .onion address.</returns>
        public static bool IsOnion(string? url) => HostEndsWith(url, ".onion");

        /// <summary>True when the URL's host is an I2P site (ends in .i2p).</summary>
        /// <returns>True for a .i2p address.</returns>
        public static bool IsI2p(string? url) => HostEndsWith(url, ".i2p");

        private static bool HostEndsWith(string? url, string suffix)
        {
            if (string.IsNullOrWhiteSpace(url)
                || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
                || string.IsNullOrEmpty(uri.Host))
            {
                return false;
            }

            return uri.Host.TrimEnd('.').EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when the URL points at a Tor (.onion) or I2P (.i2p / .b32.i2p)
        /// hidden service. The main directory Link must be clearnet; hidden-service
        /// addresses belong in the alternate link fields.
        /// </summary>
        /// <returns></returns>
        public static bool IsOnionOrI2p(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            var host = url.Trim();
            if (Uri.TryCreate(host, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            {
                host = uri.Host;
            }

            host = host.ToLowerInvariant();
            return host.EndsWith(".onion", StringComparison.Ordinal)
                   || host.EndsWith(".i2p", StringComparison.Ordinal);
        }

        /// <summary>
        /// True when free text contains something that looks like a URL — an
        /// http(s)/ftp scheme, a "www." prefix, or a bare domain with a common TLD.
        /// Used to reject links pasted into free-text fields (Description, Note) where
        /// they don't belong; real links go in the dedicated Link fields.
        /// </summary>
        public static bool ContainsUrl(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (text.Length > MaxUrlScanLength)
            {
                text = text.Substring(0, MaxUrlScanLength);
            }

            try
            {
                return UrlInTextRegex.IsMatch(text);
            }
            catch (RegexMatchTimeoutException)
            {
                // Input that stalls the matcher is treated as containing a link, so it is rejected.
                return true;
            }
        }

        public static string NormalizeUrl(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                throw new ArgumentException("URL cannot be null or empty.", nameof(url));
            }

            // Remove multiple slashes (except for the protocol part)
            string normalizedUrl = Regex.Replace(url, "(?<!:)/{2,}", "/");

            // Remove the ending slash if present
            if (normalizedUrl.EndsWith("/"))
            {
                normalizedUrl = normalizedUrl.TrimEnd('/');
            }

            return normalizedUrl;
        }

        public static string MakeFullUrl(string domain, string relativePath)
        {
            // ensure the domain has no trailing slash before building
            var baseUri = new Uri(domain.TrimEnd('/'), UriKind.Absolute);

            // combine domain + path
            var fullUri = new Uri(baseUri, relativePath);

            // AbsoluteUri gives you the normalized URL, then TrimEnd removes any trailing slash
            return fullUri.AbsoluteUri.TrimEnd('/');
        }

        /// <summary>
        /// The lower-cased host of a URL (www. stripped), or null if it can't be parsed.
        /// </summary>
        public static string? TryGetHost(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            var candidate = url.Trim();

            // Uri needs a scheme; add one so bare "example.com/x" parses.
            if (!candidate.Contains("://", StringComparison.Ordinal))
            {
                candidate = "https://" + candidate;
            }

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal))
            {
                host = host.Substring(4);
            }

            return host;
        }

        /// <summary>
        /// True when two URLs are on the same site — same host, or one host is a subdomain of
        /// the other (e.g. "pay.example.com" vs "example.com", or a page on the same .onion).
        /// The leading-dot comparison means "evilexample.com" does NOT match "example.com".
        /// Used to require that a proof/acceptance link lives on the reviewed site itself.
        /// </summary>
        public static bool HostsRelated(string? urlA, string? urlB)
        {
            var a = TryGetHost(urlA);
            var b = TryGetHost(urlB);

            if (a is null || b is null)
            {
                return false;
            }

            // On a shared zone (wildcard-IP DNS such as sslip.io, free hosting such as github.io) a
            // "subdomain" belongs to whoever asks for it, so only the exact same host counts.
            // On 2026-12-19 a fake order page on "<attacker-ip>.<listing-host>.sslip.io" passed as
            // the listing's own site.
            if (IsSharedHostZone(a) || IsSharedHostZone(b))
            {
                return a == b;
            }

            return a == b
                || a.EndsWith("." + b, StringComparison.Ordinal)
                || b.EndsWith("." + a, StringComparison.Ordinal);
        }

        // Zones where anyone can get a name: wildcard-IP DNS, tunnels, dynamic DNS and free hosting.
        private static readonly string[] SharedHostZones =
        [
            "github.io", "gitlab.io", "pages.dev", "workers.dev", "vercel.app", "netlify.app", "web.app", "firebaseapp.com",
            "herokuapp.com", "onrender.com", "fly.dev", "railway.app", "up.railway.app", "neocities.org", "blogspot.com",
            "wordpress.com", "wixsite.com", "weebly.com", "webflow.io", "carrd.co", "glitch.me", "replit.app", "repl.co",
            "surge.sh", "azurewebsites.net", "cloudfront.net", "amazonaws.com", "appspot.com", "duckdns.org", "ddns.net",
            "no-ip.org", "hopto.org", "dynu.net", "freeddns.org", "myshopify.com", "bigcartel.com", "itch.io",
            "substack.com", "notion.site", "codeberg.page", "sourcehut.org", "srht.site", "deno.dev", "nekoweb.org",
        ];

        /// <summary>
        /// True when the host sits in a zone where anyone can get a name of their own (free hosting,
        /// dynamic DNS, tunnels, wildcard-IP DNS such as sslip.io). Two different hosts in such a
        /// zone are different sites, even when one name ends with the other.
        /// </summary>
        /// <returns>True for a host in a shared zone.</returns>
        public static bool IsSharedHostZone(string? host)
        {
            var h = (host ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
            if (h.Length == 0)
            {
                return false;
            }

            return DirectoryManager.Utilities.Validation.ProbeContentRules.IsTestingHost(h)
                || SharedHostZones.Any(z => h == z || h.EndsWith("." + z, StringComparison.Ordinal));
        }
            // File types a listing link must never point at: programs, scripts, installers, disk
        // images and archives. A business links to its website, not to a file to download.
        // Plain web pages (.html/.php/...) stay allowed: plenty of real sites use them.
        private static readonly HashSet<string> BlockedFileExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            "exe", "msi", "msix", "msixbundle", "appx", "appxbundle", "scr", "pif", "cpl", "dll", "sys",
            "bat", "cmd", "ps1", "psm1", "vbs", "vbe", "js", "jse", "mjs", "wsf", "wsh", "hta", "lnk", "reg", "inf",
            "jar", "apk", "xapk", "apks", "apkm", "aab", "ipa", "dmg", "pkg", "mpkg", "app", "deb", "rpm", "appimage",
            "snap", "flatpakref", "run", "bin", "sh", "command", "iso", "img", "vhd", "vhdx",
            "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "tbz2", "xz", "txz", "zst", "cab", "arj", "lz", "lzh",
            "docm", "xlsm", "pptm", "dotm", "xlam", "svg", "svgz",
        };

        /// <summary>
        /// The file extension (lower case, no dot) when <paramref name="url"/> points straight at a
        /// program, script, installer, disk image or archive (e.g. ".../setup.exe", ".../app.apk",
        /// ".../files.zip"); otherwise null. Only the last path segment counts, so the domain
        /// itself (".com") and query strings never trigger it.
        /// </summary>
        public static string? BlockedFileExtension(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            var candidate = url.Trim();
            if (!candidate.Contains("://", StringComparison.Ordinal))
            {
                candidate = "https://" + candidate;
            }

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            {
                return null;
            }

            var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
            var lastSegment = path[(path.LastIndexOf('/') + 1)..];
            var dot = lastSegment.LastIndexOf('.');
            if (dot <= 0 || dot == lastSegment.Length - 1)
            {
                return null;
            }

            var ext = lastSegment[(dot + 1)..].Trim().ToLowerInvariant();
            return BlockedFileExtensions.Contains(ext) ? ext : null;
        }

        /// <summary>
        /// A comparison key for "is this the same link?": ignores http vs https, a leading
        /// "www.", letter case, a trailing slash and any #fragment. Null when blank or unparsable.
        /// </summary>
        public static string? LinkKey(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            var candidate = url.Trim();
            if (!candidate.Contains("://", StringComparison.Ordinal))
            {
                candidate = "https://" + candidate;
            }

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal))
            {
                host = host[4..];
            }

            var path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
            var query = uri.Query.ToLowerInvariant();
            return host + (uri.IsDefaultPort ? string.Empty : ":" + uri.Port) + path + query;
        }

        /// <summary>
        /// A domain as stored in the blocked-domains list: lower case, no scheme, path, port,
        /// trailing dot or leading "www." ("https://www.Muse.ai/files/x" → "muse.ai").
        /// Null when blank or not a host name with at least one dot.
        /// </summary>
        public static string? NormalizeDomain(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var candidate = value.Trim();
            if (candidate.StartsWith("*.", StringComparison.Ordinal))
            {
                candidate = candidate[2..];
            }

            if (!candidate.Contains("://", StringComparison.Ordinal))
            {
                candidate = "https://" + candidate;
            }

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            var host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
            if (host.StartsWith("www.", StringComparison.Ordinal))
            {
                host = host[4..];
            }

            return host.Contains('.', StringComparison.Ordinal) ? host : null;
        }

        /// <summary>
        /// The blocked domain that <paramref name="url"/> is on, or null. A blocked domain also
        /// covers all of its subdomains ("muse.ai" blocks "files.muse.ai" but not "notmuse.ai").
        /// </summary>
        public static string? MatchBlockedDomain(string? url, IEnumerable<string> blockedDomains)
        {
            var host = NormalizeDomain(url);
            if (host == null)
            {
                return null;
            }

            foreach (var raw in blockedDomains)
            {
                var blocked = NormalizeDomain(raw);
                if (blocked != null
                    && (host == blocked || host.EndsWith("." + blocked, StringComparison.Ordinal)))
                {
                    return blocked;
                }
            }

            return null;
        }

        /// <summary>True when both URLs are the same link (see <see cref="LinkKey"/>).</summary>
        public static bool SameLink(string? a, string? b)
        {
            var ka = LinkKey(a);
            return ka is not null && ka == LinkKey(b);
        }
    }
}
