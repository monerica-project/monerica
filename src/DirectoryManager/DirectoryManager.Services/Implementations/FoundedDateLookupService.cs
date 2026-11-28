using System.Globalization;
using System.Net;
using System.Text.Json;
using DirectoryManager.Services.Interfaces;

namespace DirectoryManager.Services.Implementations
{
    /// <summary>
    /// Founded date from a listing's links. Per link, in this order:
    /// <list type="bullet">
    /// <item>GitHub / GitLab / Codeberg: the repository's (or account's) creation date from the platform API;</item>
    /// <item>a subreddit: its creation date;</item>
    /// <item>the business's own domain: the domain registration date (RDAP, then WHOIS);</item>
    /// <item>otherwise, or when the registry hides the date (.de, .ch, .eu...), the first Wayback Machine capture
    /// of that exact site or page.</item>
    /// </list>
    /// A page on a shared platform (t.me, x.com, linktr.ee, *.vercel.app...) never uses the platform's
    /// own domain date. Links that say nothing about when the business started (Amazon, Google Maps,
    /// Wikipedia...) and onion/i2p/IP links are skipped.
    /// </summary>
    public sealed class FoundedDateLookupService : IFoundedDateLookupService
    {
        private static readonly DateOnly Earliest = new DateOnly(1991, 1, 1);

        // Profiles and pages on platforms everybody shares: the platform's domain date is meaningless.
        private static readonly HashSet<string> SharedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "t.me", "telegram.me", "telegram.org", "youtube.com", "youtu.be", "x.com", "twitter.com",
            "instagram.com", "facebook.com", "fb.com", "tiktok.com", "linkedin.com", "linktr.ee", "cointr.ee",
            "discord.com", "medium.com", "substack.com",
            "bitcointalk.org", "wordpress.com", "blogspot.com", "sourceforge.net", "bitbucket.org",
            "play.google.com", "apps.apple.com", "f-droid.org", "addons.mozilla.org", "chromewebstore.google.com",
            "npmjs.com", "pypi.org", "odysee.com", "rumble.com", "patreon.com", "ko-fi.com", "keybase.io",
            "nostr.com", "primal.net", "njump.me", "mastodon.social", "github.io", "gitlab.io", "codeberg.page",
            "vercel.app", "netlify.app", "pages.dev", "web.app", "firebaseapp.com", "is-a.dev", "onrender.com",
            "herokuapp.com", "carrd.co", "wixsite.com", "square.site", "myshopify.com", "neocities.org",
            "sites.google.com", "notion.site", "gitbook.io", "readthedocs.io", "libre-market.com",
        };

        // Links that are not the business itself (shortened shop links, maps, encyclopedias...).
        private static readonly HashSet<string> NoDateHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "amzn.to", "a.co", "amazon.com", "goo.gl", "maps.app.goo.gl", "maps.google.com",
            "wikipedia.org", "tradingview.com", "metrics.torproject.org", "coinmarketcap.com", "coingecko.com",

            // Chat invites and relay servers: the server's age is not the group's.
            "simplex.im", "discord.gg", "matrix.to",
        };

        private readonly HttpClient http;
        private readonly IDomainRegistrationDateService domains;

        public FoundedDateLookupService(HttpClient http, IDomainRegistrationDateService domains)
        {
            this.http = http ?? throw new ArgumentNullException(nameof(http));
            this.domains = domains ?? throw new ArgumentNullException(nameof(domains));
        }

        public enum LinkKind
        {
            Skip,
            GitHub,
            GitLab,
            Codeberg,
            Subreddit,
            SharedPage,
            OwnDomain,
        }

        /// <summary>What kind of link this is, and the platform path (owner/repo, subreddit...) or host.</summary>
        /// <returns>The kind and its key, e.g. (GitHub, "owner/repo") or (OwnDomain, "shop.example.com").</returns>
        public static (LinkKind Kind, string Key) Classify(string? link)
        {
            if (string.IsNullOrWhiteSpace(link))
            {
                return (LinkKind.Skip, string.Empty);
            }

            var raw = link.Trim();
            if (!raw.Contains("://", StringComparison.Ordinal))
            {
                raw = "https://" + raw;
            }

            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return (LinkKind.Skip, string.Empty);
            }

            var host = uri.Host.TrimEnd('.').ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal))
            {
                host = host.Substring(4);
            }

            if (host.EndsWith(".onion", StringComparison.Ordinal) || host.EndsWith(".i2p", StringComparison.Ordinal) ||
                IPAddress.TryParse(host, out _) || !host.Contains('.', StringComparison.Ordinal))
            {
                return (LinkKind.Skip, string.Empty);
            }

            if (MatchesAny(host, NoDateHosts))
            {
                return (LinkKind.Skip, string.Empty);
            }

            var segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (host == "github.com" && segs.Length >= 1)
            {
                return (LinkKind.GitHub, segs.Length >= 2 ? $"{segs[0]}/{TrimGit(segs[1])}" : segs[0]);
            }

            if (host.EndsWith(".github.io", StringComparison.Ordinal))
            {
                var owner = host.Substring(0, host.Length - ".github.io".Length);
                return (LinkKind.GitHub, $"{owner}/{owner}.github.io");
            }

            if (host == "gitlab.com" && segs.Length >= 1)
            {
                var parts = segs.TakeWhile(s => s != "-").Select(TrimGit).ToArray();
                return (LinkKind.GitLab, string.Join('/', parts));
            }

            if (host == "codeberg.org" && segs.Length >= 1)
            {
                return (LinkKind.Codeberg, segs.Length >= 2 ? $"{segs[0]}/{TrimGit(segs[1])}" : segs[0]);
            }

            if ((host == "reddit.com" || host == "old.reddit.com") && segs.Length >= 2 && segs[0] == "r")
            {
                return (LinkKind.Subreddit, segs[1]);
            }

            if (MatchesAny(host, SharedHosts))
            {
                // A subdomain on a shared host (name.vercel.app) is the business's own site; a path on
                // the shared host itself (t.me/name) is its page there; the bare platform says nothing.
                if (!SharedHosts.Contains(host))
                {
                    return (LinkKind.SharedPage, host);
                }

                // Keep the query: on youtube.com/playlist?list=... or bitcointalk.org/index.php?topic=...
                // it is the only part that names the page.
                return segs.Length == 0
                    ? (LinkKind.Skip, string.Empty)
                    : (LinkKind.SharedPage, host + "/" + string.Join('/', segs) + uri.Query);
            }

            return (LinkKind.OwnDomain, host);
        }

        public async Task<FoundedDateResult?> LookupAsync(IEnumerable<string?> links, CancellationToken ct = default)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var link in links ?? Enumerable.Empty<string?>())
            {
                var (kind, key) = Classify(link);
                if (kind == LinkKind.Skip || !seen.Add(kind + ":" + key))
                {
                    continue;
                }

                FoundedDateResult? found;
                try
                {
                    found = await this.LookupOneAsync(kind, key, link!, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Best effort: a failed lookup never blocks anything; try the next link.
                    found = null;
                }

                if (found is not null && found.Date >= Earliest && found.Date <= DateOnly.FromDateTime(DateTime.UtcNow))
                {
                    return found;
                }
            }

            return null;
        }

        private static bool MatchesAny(string host, HashSet<string> set)
        {
            if (set.Contains(host))
            {
                return true;
            }

            foreach (var h in set)
            {
                if (host.EndsWith("." + h, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string TrimGit(string s) =>
            s.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;

        private static DateOnly? ParseDate(string? s) =>
            DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
                ? DateOnly.FromDateTime(d.UtcDateTime)
                : null;

        private async Task<FoundedDateResult?> LookupOneAsync(LinkKind kind, string key, string link, CancellationToken ct)
        {
            switch (kind)
            {
                case LinkKind.GitHub:
                    {
                        var owner = key.Split('/')[0];
                        var d = key.Contains('/', StringComparison.Ordinal)
                            ? await this.JsonDateAsync($"https://api.github.com/repos/{key}", "created_at", ct).ConfigureAwait(false)
                            : null;
                        if (d is not null)
                        {
                            return new FoundedDateResult(d.Value, $"GitHub repository created ({key})");
                        }

                        d = await this.JsonDateAsync($"https://api.github.com/users/{owner}", "created_at", ct).ConfigureAwait(false);
                        return d is null ? null : new FoundedDateResult(d.Value, $"GitHub account created ({owner})");
                    }

                case LinkKind.GitLab:
                    {
                        var d = await this.JsonDateAsync($"https://gitlab.com/api/v4/projects/{Uri.EscapeDataString(key)}", "created_at", ct).ConfigureAwait(false);
                        if (d is not null)
                        {
                            return new FoundedDateResult(d.Value, $"GitLab project created ({key})");
                        }

                        d = await this.JsonDateAsync($"https://gitlab.com/api/v4/groups/{Uri.EscapeDataString(key)}", "created_at", ct).ConfigureAwait(false);
                        return d is null ? null : new FoundedDateResult(d.Value, $"GitLab group created ({key})");
                    }

                case LinkKind.Codeberg:
                    {
                        var owner = key.Split('/')[0];
                        var d = key.Contains('/', StringComparison.Ordinal)
                            ? await this.JsonDateAsync($"https://codeberg.org/api/v1/repos/{key}", "created_at", ct).ConfigureAwait(false)
                            : null;
                        if (d is not null)
                        {
                            return new FoundedDateResult(d.Value, $"Codeberg repository created ({key})");
                        }

                        d = await this.JsonDateAsync($"https://codeberg.org/api/v1/users/{owner}", "created", ct).ConfigureAwait(false);
                        return d is null ? null : new FoundedDateResult(d.Value, $"Codeberg account created ({owner})");
                    }

                case LinkKind.Subreddit:
                    {
                        using var doc = await this.GetJsonAsync($"https://www.reddit.com/r/{Uri.EscapeDataString(key)}/about.json", ct).ConfigureAwait(false);
                        if (doc is not null &&
                            doc.RootElement.TryGetProperty("data", out var data) &&
                            data.TryGetProperty("created_utc", out var c) &&
                            c.TryGetDouble(out var secs))
                        {
                            var d = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds((long)secs).UtcDateTime);
                            return new FoundedDateResult(d, $"subreddit created (r/{key})");
                        }

                        return await this.WaybackAsync($"reddit.com/r/{key}", exact: false, ct).ConfigureAwait(false);
                    }

                case LinkKind.SharedPage:
                    return await this.WaybackAsync(key, exact: key.Contains('/', StringComparison.Ordinal), ct).ConfigureAwait(false);

                case LinkKind.OwnDomain:
                    {
                        var reg = await this.domains.GetDomainRegistrationDateAsync(link, ct).ConfigureAwait(false);
                        if (reg is not null)
                        {
                            return new FoundedDateResult(reg.Value, $"domain registration ({key})");
                        }

                        return await this.WaybackAsync(key, exact: false, ct).ConfigureAwait(false);
                    }

                default:
                    return null;
            }
        }

        /// <summary>Earliest successful Wayback Machine capture of a site (host) or one page (exact).</summary>
        private async Task<FoundedDateResult?> WaybackAsync(string target, bool exact, CancellationToken ct)
        {
            var url = "https://web.archive.org/cdx/search/cdx?output=json&limit=1&fl=timestamp&filter=statuscode:200" +
                      "&matchType=" + (exact ? "exact" : target.Contains('/', StringComparison.Ordinal) ? "prefix" : "host") + "&url=" + Uri.EscapeDataString(target);
            using var doc = await this.GetJsonAsync(url, ct).ConfigureAwait(false);

            // [["timestamp"],["20190423120000"]]
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 2)
            {
                return null;
            }

            var ts = doc.RootElement[1][0].GetString();
            if (ts is null || ts.Length < 8 ||
                !DateOnly.TryParseExact(ts.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                return null;
            }

            return new FoundedDateResult(d, $"first Wayback Machine capture ({target})");
        }

        private async Task<DateOnly?> JsonDateAsync(string url, string property, CancellationToken ct)
        {
            using var doc = await this.GetJsonAsync(url, ct).ConfigureAwait(false);
            return doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object &&
                   doc.RootElement.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String
                ? ParseDate(v.GetString())
                : null;
        }

        private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await this.http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }
    }
}
