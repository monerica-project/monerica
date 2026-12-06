using System.Net;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.StaticPublishing;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.CloudflareChecker
{
    /// <summary>
    /// Looks up every listing's main website and records whether its address is on Cloudflare's network.
    /// Only DNS is used: nothing is requested from the listed sites.
    /// </summary>
    public static class CloudflareCheckRun
    {
        public const string AuditUser = "cloudflare-check";

        /// <summary>Above this many changed pages the mirror is asked for one full crawl instead.</summary>
        private const int FullCrawlAbove = 300;

        public delegate Task<IPAddress[]> Resolver(string host, CancellationToken ct);

        public sealed record Outcome(int Checked, int Yes, int No, int Failed, int FirstAnswers, int Switched, string? Aborted);

        /// <summary>Yes when any address is Cloudflare's, No when there are addresses and none is, Unknown when the lookup failed.</summary>
        public static (CloudflareUsage Result, string Evidence) Classify(CloudflareNetwork network, IPAddress[]? addresses, string? error)
        {
            if (addresses == null || addresses.Length == 0)
            {
                return (CloudflareUsage.Unknown, Clip("lookup failed: " + (error ?? "no addresses")));
            }

            var shown = string.Join(", ", addresses.Take(4).Select(a => a.ToString())) + (addresses.Length > 4 ? ", …" : string.Empty);
            return addresses.Any(network.Contains)
                ? (CloudflareUsage.Yes, Clip("Cloudflare address: " + shown))
                : (CloudflareUsage.No, Clip("not Cloudflare: " + shown));
        }

        public static async Task<Outcome> RunAsync(
            ApplicationDbContext db, CloudflareNetwork network, CloudflareCheckerOptions options, Resolver resolve, DateTime nowUtc, CancellationToken ct)
        {
            var listings = await db.DirectoryEntries
                .Where(e => e.DirectoryStatus != DirectoryStatus.Removed)
                .OrderBy(e => e.DirectoryEntryId)
                .ToListAsync(ct);

            // The job runs every hour, but a listing is only looked up when it is due: never checked, its
            // web address changed since the last lookup, its answer is a week old, or (no answer yet
            // because the lookup failed) the last try was a day ago.
            var lastLogs = await db.CloudflareCheckLogs
                .GroupBy(l => l.DirectoryEntryId)
                .Select(g => new { g.Key, At = g.Max(l => l.CheckedUtc) })
                .Join(db.CloudflareCheckLogs, x => new { Id = x.Key, x.At }, l => new { Id = l.DirectoryEntryId, At = l.CheckedUtc }, (x, l) => new { x.Key, x.At, l.Host })
                .ToListAsync(ct);
            var lastLog = lastLogs.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First());
            var recheckAfter = TimeSpan.FromDays(Math.Max(1, options.RecheckDays)) - TimeSpan.FromHours(1);
            var retryAfter = TimeSpan.FromHours(Math.Max(1, options.RetryFailedHours)) - TimeSpan.FromMinutes(10);

            var hostOf = listings.ToDictionary(e => e.DirectoryEntryId, e => CloudflareNetwork.PublicHost(e.Link));
            listings = listings.Where(e =>
            {
                var host = hostOf[e.DirectoryEntryId];
                if (host == null)
                {
                    return false;
                }

                if (!lastLog.TryGetValue(e.DirectoryEntryId, out var last) || !string.Equals(last.Host, host, StringComparison.Ordinal))
                {
                    return true;
                }

                return e.Cloudflare.IsShown()
                    ? nowUtc - (e.CloudflareCheckedUtc ?? last.At) >= recheckAfter
                    : nowUtc - last.At >= retryAfter;
            }).ToList();
            if (listings.Count == 0)
            {
                return new Outcome(0, 0, 0, 0, 0, 0, null);
            }

            var hosts = listings.Select(e => hostOf[e.DirectoryEntryId]!).Distinct(StringComparer.Ordinal).ToList();

            // One lookup per distinct host, a few at a time, one retry.
            var found = new Dictionary<string, (CloudflareUsage Result, string Evidence)>(StringComparer.Ordinal);
            using var gate = new SemaphoreSlim(Math.Clamp(options.Concurrency, 1, 32));
            var tasks = hosts.Select(async host =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    IPAddress[]? addresses = null;
                    string? error = null;
                    for (int attempt = 0; attempt < 2 && addresses == null; attempt++)
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.LookupTimeoutSeconds, 2, 60)));
                        try
                        {
                            addresses = await resolve(host, timeout.Token);
                        }
                        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException or ArgumentException)
                        {
                            error = ex is OperationCanceledException ? "timed out" : ex.Message;
                        }
                    }

                    var verdict = Classify(network, addresses, error);
                    lock (found)
                    {
                        found[host] = verdict;
                    }
                }
                finally
                {
                    gate.Release();
                }
            }).ToList();
            await Task.WhenAll(tasks);

            int failed = found.Values.Count(v => v.Result == CloudflareUsage.Unknown);
            if (hosts.Count >= 20 && failed > hosts.Count * options.MaxFailedShare)
            {
                return new Outcome(hosts.Count, 0, 0, failed, 0, 0, $"{failed} of {hosts.Count} lookups failed, so DNS on this server looks broken");
            }

            var checkedListings = listings.Where(e => hostOf[e.DirectoryEntryId] != null).ToList();
            int known = checkedListings.Count(e => e.Cloudflare.IsShown());
            int wouldSwitch = checkedListings.Count(e => e.Cloudflare.IsShown()
                && found[hostOf[e.DirectoryEntryId]!].Result.IsShown() && found[hostOf[e.DirectoryEntryId]!].Result != e.Cloudflare);
            if (known >= 50 && wouldSwitch > known * options.MaxSwitchedShare)
            {
                return new Outcome(hosts.Count, 0, 0, failed, 0, 0, $"{wouldSwitch} of {known} listings would switch in one run, which is not believable");
            }

            var firstAnswers = new List<DirectoryEntry>();
            var switched = new List<DirectoryEntry>();
            foreach (var e in checkedListings)
            {
                var host = hostOf[e.DirectoryEntryId]!;
                var (result, evidence) = found[host];
                var previous = e.Cloudflare;
                bool changed = result.IsShown() && result != previous;

                db.CloudflareCheckLogs.Add(new CloudflareCheckLog
                {
                    DirectoryEntryId = e.DirectoryEntryId,
                    CheckedUtc = nowUtc,
                    Host = host.Length > 255 ? host[..255] : host,
                    Previous = previous,
                    Result = result,
                    Changed = changed,
                    Evidence = evidence,
                });

                if (!result.IsShown())
                {
                    continue; // lookup failed: the listing keeps what it had
                }

                e.CloudflareCheckedUtc = nowUtc;
                if (!changed)
                {
                    continue;
                }

                e.Cloudflare = result;
                (previous.IsShown() ? switched : firstAnswers).Add(e);
            }

            await db.SaveChangesAsync(ct);

            // History: a listing's first answer is written onto its latest snapshot (a baseline, no new
            // revision); a real switch gets a new snapshot, so it shows on the public change history.
            foreach (var e in firstAnswers)
            {
                var latestId = await db.DirectoryEntriesAudit
                    .Where(a => a.DirectoryEntryId == e.DirectoryEntryId)
                    .OrderByDescending(a => a.DirectoryEntriesAuditId)
                    .Select(a => (int?)a.DirectoryEntriesAuditId)
                    .FirstOrDefaultAsync(ct);
                if (latestId is int id)
                {
                    await db.DirectoryEntriesAudit
                        .Where(a => a.DirectoryEntriesAuditId == id && a.Cloudflare == CloudflareUsage.Unknown)
                        .ExecuteUpdateAsync(s => s.SetProperty(a => a.Cloudflare, e.Cloudflare), ct);
                }
            }

            foreach (var e in switched)
            {
                var snapshot = await db.DirectoryEntriesAudit.AsNoTracking()
                    .Where(a => a.DirectoryEntryId == e.DirectoryEntryId)
                    .OrderByDescending(a => a.DirectoryEntriesAuditId)
                    .FirstOrDefaultAsync(ct);
                if (snapshot == null)
                {
                    continue;
                }

                snapshot.DirectoryEntriesAuditId = 0;
                snapshot.SubCategory = null;
                snapshot.Cloudflare = e.Cloudflare;
                snapshot.UpdateDate = nowUtc;
                snapshot.UpdatedByUserId = AuditUser;
                db.DirectoryEntriesAudit.Add(snapshot);
            }

            await db.SaveChangesAsync(ct);

            // The static mirror republishes the listing pages whose shown answer changed.
            var changedKeys = firstAnswers.Concat(switched).Select(e => e.DirectoryEntryKey).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
            if (changedKeys.Count > FullCrawlAbove)
            {
                await new StaticPublishRepository(db).EnqueueAsync(
                    new[] { StaticPublishConstants.FullCrawlPath }, "Cloudflare check: many listings updated", StaticPublishConstants.SourceForced, nowUtc, ct);
            }
            else if (changedKeys.Count > 0)
            {
                await new StaticPublishRepository(db).EnqueueAsync(
                    changedKeys.Select(k => "/site/" + k), "Cloudflare check", StaticPublishConstants.SourceInstant, nowUtc, ct);
            }

            if (options.LogRetentionDays > 0)
            {
                var cutoff = nowUtc.AddDays(-options.LogRetentionDays);
                await db.CloudflareCheckLogs.Where(l => l.CheckedUtc < cutoff).ExecuteDeleteAsync(ct);
            }

            return new Outcome(
                hosts.Count,
                found.Values.Count(v => v.Result == CloudflareUsage.Yes),
                found.Values.Count(v => v.Result == CloudflareUsage.No),
                failed,
                firstAnswers.Count,
                switched.Count,
                null);
        }

        private static string Clip(string s) => s.Length <= 400 ? s : s[..400];
    }
}
