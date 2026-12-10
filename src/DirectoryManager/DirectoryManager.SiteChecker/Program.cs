using DirectoryManager.Data.Constants;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Extensions;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.SiteChecker.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

Console.WriteLine("Starting SiteChecker");

const string UserAgentHeader = "UserAgent:Header";
const string TorProxyHostKey = "TorProxy:Host";
const string TorProxyPortKey = "TorProxy:Port";
const string SiteOfflineMessage = "site offline";
const string SslProblemPrefix = "SSL certificate problem";
const string AdditionalSubcategoryLinkPrefix = "Additional subcategory link offline";

// Keep this in sync with DirectoryManager.Web.Constants.IntegerConstants.MaxAdditionalLinks.
// The edit form and the admin approval/sync path both cap related links at 3,
// so the offline submission must carry forward at most the same number.
const int MaxRelatedLinks = 3;

// Build configuration. appsettings.{Environment}.json (e.g. Production)
// auto-overlays appsettings.json — that's how deploy-jobs.sh injects the
// real DB connection and TorProxy settings on the server without touching
// the committed appsettings.json. Environment is set by the systemd unit
// (DOTNET_ENVIRONMENT=Production).
var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

var config = new ConfigurationBuilder()
    .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
    .AddJsonFile(DirectoryManager.Common.Constants.StringConstants.AppSettingsFileName, optional: false, reloadOnChange: false)
    .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
    .Build();

var userAgentHeader = config[UserAgentHeader]
    ?? throw new InvalidOperationException($"{UserAgentHeader} is missing.");

var torHost = config[TorProxyHostKey] ?? "127.0.0.1";
var torPort = int.TryParse(config[TorProxyPortKey], out var p) ? p : 9050;

// An onion must come back unreachable this many CONSECUTIVE runs before it is flagged
// offline (a single flaky/slow Tor run is never enough). Tunable via appsettings
// ("SiteCheck:OnionFlagThreshold"); defaults to 3. Definitive "gone" responses
// (404/410/521) still flag immediately, regardless of this.
var onionFlagThreshold = int.TryParse(config["SiteCheck:OnionFlagThreshold"], out var oft) && oft > 0
    ? oft
    : 3;

// TryStartTorAsync's first check is IsTorAvailable(host, port) — a TCP probe.
// On Linux production, system tor@default is already listening on 9050, so
// this short-circuits and returns true without ever launching tor.exe (which
// is fine, because tor.exe wouldn't run on Linux anyway).
// On Windows dev, IsTorAvailable returns false, so it proceeds to start the
// bundled tor.exe from the publish output.
// A reachable site must present a bad TLS certificate this many CONSECUTIVE weekly runs
// before it is flagged (certificates often lapse for a day or two and get renewed).
// Tunable via "SiteCheck:SslFlagThreshold"; defaults to 2.
var sslFlagThreshold = int.TryParse(config["SiteCheck:SslFlagThreshold"], out var sft) && sft > 0
    ? sft
    : 2;

// Diagnostic: `SiteChecker --ssl-check <url> [<url>...]` prints each certificate verdict and exits.
if (args.Length > 1 && args[0] == "--ssl-check")
{
    foreach (var sslUrl in args.Skip(1))
    {
        var (sslChecked, sslProblem) = await DirectoryManager.Utilities.Helpers.SslCertificateInspector
            .InspectAsync(sslUrl, TimeSpan.FromSeconds(15));
        Console.WriteLine($"[ssl] {sslUrl} → {(sslChecked ? (sslProblem ?? "OK") : "could not inspect")}");
    }

    return;
}

var torExePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tor", "tor.exe");
bool torAvailable = await TorWebPageChecker.TryStartTorAsync(torExePath, torHost, torPort);

// ── Diagnostic logger ─────────────────────────────────────────────────────
var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
var logPath = Path.Combine(logDir, "sitecheck-diag.log");
var diagLogger = new DiagnosticLogger(logPath);
Console.WriteLine($"Diagnostic log: {logPath}");

// Register services
var serviceProvider = new ServiceCollection()
    .AddDbContext<ApplicationDbContext>(options =>
        DirectoryManager.Data.DbContextInfo.DbProvider.Configure(options, config))
    .AddDbRepositories()
    .AddSingleton(diagLogger)
    .AddSingleton(new WebPageChecker(userAgentHeader, timeout: null, logger: diagLogger, secondOpinion: new CheckHostClient(diagLogger)))
    .AddSingleton(new TorWebPageChecker(userAgentHeader, torHost, torPort, timeout: TimeSpan.FromSeconds(30), logger: diagLogger))
    .BuildServiceProvider();

var entriesRepo = serviceProvider.GetRequiredService<IDirectoryEntryRepository>();
var allEntries = await entriesRepo.GetAllIdsAndUrlsAsync();

// Clearnet: 10 concurrent checks.
// Tor: 6 concurrent. Higher concurrency can cause the occasional circuit-exhaustion
// false negative, but that is now harmless — a false "inconclusive" only nudges a
// streak by one and needs OnionFlagThreshold consecutive runs to matter, so it can
// never flag a live onion on its own. The payoff is a much faster sweep.
var semaphore = new SemaphoreSlim(10);
var torSemaphore = new SemaphoreSlim(6);

var tasks = allEntries
    .Select(async entry =>
    {
        await semaphore.WaitAsync();
        try
        {
            await CheckAndSubmitAsync((entry.DirectoryEntryId, entry.Link), serviceProvider, torAvailable, torSemaphore);
        }
        finally
        {
            semaphore.Release();
        }
    });

await Task.WhenAll(tasks);

Console.WriteLine("-----------------");
Console.WriteLine("Done.");

diagLogger.Dispose();

// ── Helpers ───────────────────────────────────────────────────────────────

// Checks each clearnet URL in sequence — returns true if ANY are offline
async Task<bool> CheckClearnetUrlsAsync(List<string> urls, WebPageChecker checker)
{
    foreach (var url in urls)
    {
        bool isOnline = false;
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                isOnline = await checker.IsOnlineAsync(uri);
            }
        }
        catch
        {
        }

        Console.WriteLine($"[clearnet] {url} → {(isOnline ? "online" : "offline")}");

        if (!isOnline)
        {
            return true; // offline
        }
    }

    return false; // all online
}

// Checks a single .onion URL — returns its tri-state outcome (Online / Inconclusive / Offline).
async Task<CheckOutcome> CheckOnionUrlAsync(string url, TorWebPageChecker torChecker)
{
    var outcome = CheckOutcome.Inconclusive;
    try
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            outcome = await torChecker.CheckAsync(uri);
        }
    }
    catch
    {
        outcome = CheckOutcome.Inconclusive;
    }

    Console.WriteLine($"[onion] {url} → {outcome}");

    return outcome;
}

// Wraps CheckOnionUrlAsync with the Tor-specific semaphore
async Task<CheckOutcome> CheckOnionWithThrottleAsync(string url, TorWebPageChecker torChecker, SemaphoreSlim torSem)
{
    await torSem.WaitAsync();
    try
    {
        return await CheckOnionUrlAsync(url, torChecker);
    }
    finally
    {
        torSem.Release();
    }
}

async Task CheckAndSubmitAsync(
    (int DirectoryEntryId, string Link) entry,
    IServiceProvider rootProvider,
    bool torAvailable,
    SemaphoreSlim torSem)
{
    using var scope = rootProvider.CreateScope();

    var scopedEntriesRepo = scope.ServiceProvider.GetRequiredService<IDirectoryEntryRepository>();
    var scopedSubmissionRepo = scope.ServiceProvider.GetRequiredService<ISubmissionRepository>();
    var scopedEntryTagRepo = scope.ServiceProvider.GetRequiredService<IDirectoryEntryTagRepository>();
    var scopedAdditionalLinkRepo = scope.ServiceProvider.GetRequiredService<IAdditionalLinkRepository>();
    var scopedGuaranteeRepo = scope.ServiceProvider.GetRequiredService<IDirectoryEntryGuaranteeRepository>();
    var scopedStatusRepo = scope.ServiceProvider.GetRequiredService<ISiteCheckStatusRepository>();
    var checker = scope.ServiceProvider.GetRequiredService<WebPageChecker>();
    var torChecker = scope.ServiceProvider.GetRequiredService<TorWebPageChecker>();

    var dirEntry = await scopedEntriesRepo.GetByIdAsync(entry.DirectoryEntryId);
    if (dirEntry == null)
    {
        Console.WriteLine($"Entry {entry.DirectoryEntryId} not found.");
        return;
    }

    // ── 1. Build clearnet task (Link, LinkA) ──────────────────────────────
    var clearnetUrls = new[] { dirEntry.Link, dirEntry.LinkA }
        .Where(u => !string.IsNullOrWhiteSpace(u))
        .Where(u => !u!.Contains(".onion", StringComparison.OrdinalIgnoreCase) &&
                    !u!.Contains(".i2p", StringComparison.OrdinalIgnoreCase))
        .Select(u => u!)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    Task<bool> clearnetTask = clearnetUrls.Count > 0
        ? CheckClearnetUrlsAsync(clearnetUrls, checker)
        : Task.FromResult(false);

    // ── 2. Build onion task (Link2) ───────────────────────────────────────
    // If Tor is unavailable / there is no onion, treat as Online (nothing to fail).
    bool hasOnion =
        torAvailable &&
        !string.IsNullOrWhiteSpace(dirEntry.Link2) &&
        dirEntry.Link2.Contains(".onion", StringComparison.OrdinalIgnoreCase);

    Task<CheckOutcome> onionTask = hasOnion
        ? CheckOnionWithThrottleAsync(dirEntry.Link2!, torChecker, torSem)
        : Task.FromResult(CheckOutcome.Online);

    // ── 3. Run both concurrently ──────────────────────────────────────────
    await Task.WhenAll(clearnetTask, onionTask);

    bool clearnetOffline = clearnetTask.Result;      // true = definitive clearnet offline (robust verdict)
    CheckOutcome onionOutcome = onionTask.Result;

    // ── 4. Fold into cross-run streaks, then decide what to flag ───────────
    // A single bad run is NOT enough for an onion (Tor times out on live sites all the
    // time). It must fail OnionFlagThreshold consecutive runs before it flags. Clearnet
    // verdicts are already vetted by an external second opinion, so they still flag on
    // the first confirmed offline. A definitive Offline (404/410/521) flags immediately
    // in both cases. Flagging only ever queues a PENDING review submission — never an
    // auto-removal — so the moderator has the final say.
    var status = await scopedStatusRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId)
                 ?? new SiteCheckStatus { DirectoryEntryId = entry.DirectoryEntryId };

    bool clearnetShouldFlag = false;
    bool onionShouldFlag = false;
    string? sslIssueToFlag = null;

    if (clearnetUrls.Count > 0)
    {
        if (clearnetOffline)
        {
            status.ClearnetFailStreak++;
            clearnetShouldFlag = true;
        }
        else
        {
            status.ClearnetFailStreak = 0;
        }
    }

    if (hasOnion)
    {
        if (onionOutcome == CheckOutcome.Online)
        {
            status.OnionFailStreak = 0;
        }
        else
        {
            status.OnionFailStreak++;
            onionShouldFlag = onionOutcome == CheckOutcome.Offline
                              || status.OnionFailStreak >= onionFlagThreshold;

            if (onionOutcome == CheckOutcome.Inconclusive)
            {
                Console.WriteLine(
                    $"[onion] {dirEntry.Link2} inconclusive streak {status.OnionFailStreak}/{onionFlagThreshold}" +
                    (onionShouldFlag ? " → threshold reached, flagging OFFLINE" : " → not flagging yet"));
            }
        }
    }

    // ── 4b. TLS certificate of the main clearnet link ─────────────────────
    // Only looked at when the site itself is up (an offline site is already flagged above).
    // The fetches above accept any certificate on purpose, so this is the only place a bad
    // one is noticed. Flags after sslFlagThreshold consecutive runs.
    var sslUrl = clearnetUrls.FirstOrDefault(u => u!.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    if (sslUrl != null && !clearnetOffline)
    {
        var (sslChecked, sslIssue) = await DirectoryManager.Utilities.Helpers.SslCertificateInspector
            .InspectAsync(sslUrl, TimeSpan.FromSeconds(15));

        if (sslChecked && sslIssue is null)
        {
            status.SslFailStreak = 0;
            status.LastSslIssue = null;
        }
        else if (sslChecked)
        {
            status.SslFailStreak++;
            status.LastSslIssue = sslIssue;

            bool flagSsl = status.SslFailStreak >= sslFlagThreshold;
            Console.WriteLine(
                $"[ssl] {sslUrl} → {sslIssue} (streak {status.SslFailStreak}/{sslFlagThreshold})" +
                (flagSsl ? " → flagging" : " → not flagging yet"));

            if (flagSsl)
            {
                sslIssueToFlag = $"{sslIssue}; seen on {status.SslFailStreak} checks in a row";
            }
        }

        // Not inspectable (connection refused to us, timeout): leave the streak as it is.
    }

    status.LastCheckedUtc = DateTime.UtcNow;
    await scopedStatusRepo.UpsertAsync(status);

    if (sslIssueToFlag != null && !clearnetShouldFlag && !onionShouldFlag)
    {
        await CreateSslSubmissionIfNotExists(
            dirEntry,
            scopedSubmissionRepo,
            scopedEntryTagRepo,
            scopedAdditionalLinkRepo,
            scopedGuaranteeRepo,
            sslIssueToFlag);
    }

    // ── 5. Links of the listing's ADDITIONAL subcategories ────────────────
    // Only links an alternative sets itself (blank ones reuse the main links, checked above).
    // A dead alternative link is a warning for the moderator, never a removal of the listing.
    if (!clearnetShouldFlag && !onionShouldFlag)
    {
        var scopedAltRepo = scope.ServiceProvider.GetRequiredService<IDirectoryEntryAdditionalSubcategoryRepository>();
        var dead = await CheckAdditionalSubcategoryLinksAsync(dirEntry, scopedAltRepo, checker, torChecker, torAvailable, torSem);
        if (dead.Count > 0)
        {
            var problem = $"{AdditionalSubcategoryLinkPrefix}: {string.Join("; ", dead)}";
            if (!await scopedSubmissionRepo.HasPendingWithNoteContainingAsync(dirEntry.DirectoryEntryId, dirEntry.Link, AdditionalSubcategoryLinkPrefix))
            {
                await CreateAutomatedSubmissionAsync(
                    dirEntry, scopedSubmissionRepo, scopedEntryTagRepo, scopedAdditionalLinkRepo, scopedGuaranteeRepo,
                    dirEntry.DirectoryStatus, dirEntry.Note, $"(automated submission) {problem}.", problem);
            }
            else
            {
                Console.WriteLine($"Skipping additional-subcategory warning for entry ID {dirEntry.DirectoryEntryId}: one is already pending.");
            }
        }
    }

    if (clearnetShouldFlag || onionShouldFlag)
    {
        await CreateOfflineSubmissionIfNotExists(
            dirEntry,
            scopedSubmissionRepo,
            scopedEntryTagRepo,
            scopedAdditionalLinkRepo,
            scopedGuaranteeRepo,
            clearnetShouldFlag,
            onionShouldFlag);
    }
}

// Checks the links an entry's additional subcategories set themselves. Returns
// "Subcategory: url" for each one that is offline (onions only on a definitive Offline).
async Task<List<string>> CheckAdditionalSubcategoryLinksAsync(
    DirectoryEntry entry,
    IDirectoryEntryAdditionalSubcategoryRepository altRepo,
    WebPageChecker checker,
    TorWebPageChecker torChecker,
    bool torAvailable,
    SemaphoreSlim torSem)
{
    var dead = new List<string>();
    var rows = await altRepo.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId);
    foreach (var alt in rows)
    {
        var label = alt.SubCategory?.Name ?? $"subcategory {alt.SubCategoryId}";

        var clearnet = new[] { alt.Link, alt.LinkA }
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u!.Trim())
            .Where(u => !u.Contains(".onion", StringComparison.OrdinalIgnoreCase) &&
                        !u.Contains(".i2p", StringComparison.OrdinalIgnoreCase))
            .Where(u => !string.Equals(u, entry.Link, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(u, entry.LinkA, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (clearnet.Count > 0 && await CheckClearnetUrlsAsync(clearnet, checker))
        {
            dead.Add($"{label}: {clearnet[0]}");
        }

        if (torAvailable &&
            !string.IsNullOrWhiteSpace(alt.Link2) &&
            alt.Link2.Contains(".onion", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(alt.Link2.Trim(), entry.Link2, StringComparison.OrdinalIgnoreCase))
        {
            var outcome = await CheckOnionWithThrottleAsync(alt.Link2.Trim(), torChecker, torSem);
            if (outcome == CheckOutcome.Offline)
            {
                dead.Add($"{label}: {alt.Link2.Trim()}");
            }
        }
    }

    return dead;
}

async Task CreateOfflineSubmissionIfNotExists(
    DirectoryEntry entry,
    ISubmissionRepository submissionRepository,
    IDirectoryEntryTagRepository entryTagRepository,
    IAdditionalLinkRepository additionalLinkRepository,
    IDirectoryEntryGuaranteeRepository guaranteeRepository,
    bool clearnetOffline,
    bool onionOffline)
{
    // Look specifically for a pending "site offline" proposal for this entry. (The old check took
    // an ARBITRARY pending submission for the link and only skipped if that one happened to be the
    // offline one, so any other pending edit let a duplicate offline submission through each run.)
    if (await submissionRepository.HasPendingWithNoteContainingAsync(entry.DirectoryEntryId, entry.Link, SiteOfflineMessage))
    {
        Console.WriteLine($"Skipping submission for entry ID {entry.DirectoryEntryId}, already marked as '{SiteOfflineMessage}'.");
        return;
    }

    // Build a specific offline reason based on which links are down
    var offlineReason = (clearnetOffline, onionOffline) switch
    {
        (true, true) => "site offline (clearnet and tor link offline)",
        (true, false) => "site offline (clearnet link offline)",
        (false, true) => "site offline (tor link offline)",
        _ => SiteOfflineMessage
    };

    // The note has a character limit: keep the reason whole and shorten the old note if needed.
    var newNote = DirectoryManager.Data.Helpers.ListingText.AppendToNote(entry.Note, offlineReason);

    // An "offline" submission proposes removal and keeps the existing note plus the reason.
    await CreateAutomatedSubmissionAsync(
        entry, submissionRepository, entryTagRepository, additionalLinkRepository, guaranteeRepository,
        DirectoryStatus.Removed, newNote, "(automated submission)", offlineReason);
}

// A bad certificate is a warning for the moderator, not a removal: the listing's status and
// public note are proposed UNCHANGED and the problem is described in the private note to
// the admin, so approving it changes nothing and the moderator decides what to do.
async Task CreateSslSubmissionIfNotExists(
    DirectoryEntry entry,
    ISubmissionRepository submissionRepository,
    IDirectoryEntryTagRepository entryTagRepository,
    IAdditionalLinkRepository additionalLinkRepository,
    IDirectoryEntryGuaranteeRepository guaranteeRepository,
    string sslIssue)
{
    var existingSubmission = await submissionRepository.GetByLinkAndStatusAsync(entry.Link, SubmissionStatus.Pending);
    if (existingSubmission != null)
    {
        Console.WriteLine($"Skipping SSL submission for entry ID {entry.DirectoryEntryId}: a pending submission already exists for this link.");
        return;
    }

    await CreateAutomatedSubmissionAsync(
        entry, submissionRepository, entryTagRepository, additionalLinkRepository, guaranteeRepository,
        entry.DirectoryStatus, entry.Note, $"(automated submission) {SslProblemPrefix}: {sslIssue}.", $"{SslProblemPrefix}: {sslIssue}");
}

async Task CreateAutomatedSubmissionAsync(
    DirectoryEntry entry,
    ISubmissionRepository submissionRepository,
    IDirectoryEntryTagRepository entryTagRepository,
    IAdditionalLinkRepository additionalLinkRepository,
    IDirectoryEntryGuaranteeRepository guaranteeRepository,
    DirectoryStatus proposedStatus,
    string? proposedNote,
    string noteToAdmin,
    string reasonForLog)
{
    // ── Tags ──────────────────────────────────────────────────────────────
    // Tags are NOT stored on the DirectoryEntry row. They live in the
    // DirectoryEntryTag join table and must be pulled via the tag repo —
    // exactly like the edit flow (SubmissionController.SubmitEdit). The old
    // reflection-based reads of "SelectedTagIdsCsv"/"Tags" on DirectoryEntry
    // always returned null because those members don't exist there, which is
    // why offline submissions lost their tags.
    var entryTags = await entryTagRepository.GetTagsForEntryAsync(entry.DirectoryEntryId);

    var tagNames = string.Join(
        ", ",
        entryTags
            .Select(t => t.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    var selectedTagIdsCsv = string.Join(
        ",",
        entryTags.Select(t => t.TagId).Distinct());

    // ── Additional / related links ─────────────────────────────────────────
    // Additional links also live in their own table (AdditionalLink), read via
    // IAdditionalLinkRepository — same source the edit flow uses. Carry them
    // forward in the same order and with the same cap as the edit/approval path.
    var additional = await additionalLinkRepository.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId);

    var relatedLinks = (additional ?? new List<AdditionalLink>())
        .OrderBy(x => x.SortOrder)
        .ThenBy(x => x.AdditionalLinkId)
        .Select(x => x.Link)
        .Where(x => !string.IsNullOrWhiteSpace(x))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(MaxRelatedLinks)
        .ToList();

    // ── Deposit guarantees ─────────────────────────────────────────────────
    // Guarantees live in their own table (DirectoryEntryGuarantee), read via
    // IDirectoryEntryGuaranteeRepository — the same pattern as tags / related links
    // above. They are NOT a field on the DirectoryEntry row, so the reflection-driven
    // SubmissionContentMapper can never carry them. Without this block an offline
    // submission proposed zero guarantees, so approving it wiped the entry's existing
    // guarantees. Submission.Guarantees normalizes + caps them (IntegerConstants.MaxGuarantees).
    var entryGuarantees = await guaranteeRepository.GetByDirectoryEntryIdAsync(entry.DirectoryEntryId);

    var guaranteeItems = (entryGuarantees ?? new List<DirectoryEntryGuarantee>())
        .OrderBy(g => g.SortOrder)
        .ThenBy(g => g.DirectoryEntryGuaranteeId)
        .Select(g => new GuaranteeItem { Link = g.Link, Amount = g.Amount, Currency = g.Currency })
        .ToList();

    var submission = new Submission
    {
        SubmissionStatus = SubmissionStatus.Pending,
        DirectoryEntryId = entry.DirectoryEntryId,

        // Caller-owned fields (see SubmissionContentMapper.ExcludedFieldNames).
        DirectoryStatus = proposedStatus,
        Note = proposedNote,

        NoteToAdmin = noteToAdmin,

        // Tags and related links do not live on the DirectoryEntry row — they are read from their
        // own tables above and set here.
        Tags = string.IsNullOrWhiteSpace(tagNames) ? null : tagNames,
        SelectedTagIdsCsv = entryTags.Count == 0 ? null : selectedTagIdsCsv,
        RelatedLinks = relatedLinks,

        // Guarantees also live in their own table (loaded above); carry them forward so an
        // approved offline submission does not blank the entry's deposit guarantees.
        Guarantees = guaranteeItems,

        SuggestedSubCategory = null
    };

    // Carry forward EVERY shared content field from the live entry (name, links, description,
    // contact fields, KYC, founded date, source-code link, …). Reflection-driven so a newly-added
    // listing field is carried automatically and can never be silently blanked on approval — this
    // is what previously went wrong for SourceCodeLink. See SubmissionContentMapper.
    SubmissionContentMapper.CopyContentFields(entry, submission);

    await submissionRepository.CreateAsync(submission);
    Console.WriteLine(
        $"Created submission for entry ID {entry.DirectoryEntryId}: '{reasonForLog}' " +
        $"(tags: {entryTags.Count}, related links: {relatedLinks.Count}, guarantees: {guaranteeItems.Count}).");
}