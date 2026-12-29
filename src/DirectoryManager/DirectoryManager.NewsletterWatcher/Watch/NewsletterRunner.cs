using System.Text;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>
    /// Reads new issues and creates one pending submission per new project. A finished issue is
    /// remembered by its AI call log entry (kept permanently, saved together with the submissions),
    /// so an issue is never read twice and a failed one is tried again on the next run.
    /// </summary>
    public sealed class NewsletterRunner
    {
        private readonly ApplicationDbContext db;
        private readonly INewsletterFeed feed;
        private readonly IClaudeIssueService ai;
        private readonly NewsletterOptions options;

        public NewsletterRunner(ApplicationDbContext db, INewsletterFeed feed, IClaudeIssueService ai, NewsletterOptions options)
        {
            this.db = db;
            this.feed = feed;
            this.ai = ai;
            this.options = options;
        }

        public async Task<RunTotals> RunAsync(CancellationToken ct)
        {
            var issues = await this.feed.ReadAsync(ct);
            if (issues.Count == 0)
            {
                Console.WriteLine("The feed has no readable issues: has its format changed?");
                return new RunTotals(0, 0, 0, true);
            }

            var due = this.options.OnlyIssue is { Length: > 0 } only
                ? issues.Where(i => i.Link.TrimEnd('/').EndsWith(only, StringComparison.OrdinalIgnoreCase)).ToList()
                : await this.DueAsync(issues, ct);
            Console.WriteLine($"{issues.Count} issue(s) in the feed, {due.Count} to read. Newest: {issues[0].Title}.");

            int submitted = 0, skipped = 0;
            var failed = false;
            foreach (var issue in due.OrderBy(i => i.PublishedUtc).Take(this.options.MaxIssuesPerRun))
            {
                var (added, left) = await this.ReadIssueAsync(issue, ct);
                failed |= added < 0;
                submitted += Math.Max(0, added);
                skipped += left;
            }

            return new RunTotals(due.Count, submitted, skipped, failed);
        }

        private static string Subject(NewsletterIssue issue) => ProjectFilter.Cut("Newsletter: " + issue.Link, 255);

        private async Task<List<NewsletterIssue>> DueAsync(IReadOnlyList<NewsletterIssue> issues, CancellationToken ct)
        {
            var due = new List<NewsletterIssue>();
            foreach (var issue in issues.Where(i => i.PublishedUtc > this.options.StartAfterUtc))
            {
                var subject = Subject(issue);
                var calls = await this.db.AiCallLogs
                    .Where(l => l.Feature == AiCallLog.FeatureNewsletterWatch && l.SubjectName == subject)
                    .Select(l => l.Error == null)
                    .ToListAsync(ct);
                if (calls.Contains(true))
                {
                    continue;
                }

                if (calls.Count >= this.options.MaxFailedRunsPerIssue)
                {
                    Console.WriteLine($"{issue.Title}: given up after {calls.Count} failed runs (see /admin/ai-log).");
                    continue;
                }

                due.Add(issue);
            }

            return due;
        }

        private async Task<(int Added, int Skipped)> ReadIssueAsync(NewsletterIssue issue, CancellationToken ct)
        {
            var links = IssueText.Links(issue.Html);
            var keys = links.Select(SiteKey.Of).ToHashSet(StringComparer.Ordinal);
            var text = IssueText.ToText(issue.Html, this.options.MaxIssueChars);
            var known = await this.KnownSitesAsync(this.options.DryRun ? issue.PublishedUtc : DateTime.UtcNow.AddDays(1), ct);

            var request = new StringBuilder();
            request.AppendLine("## Already in the directory, or decided on before (leave these out)");
            foreach (var k in ProjectFilter.MentionedIn(text, keys, known).DistinctBy(k => k.Name + k.Urls.FirstOrDefault()))
            {
                request.AppendLine($"- {k.Name}: {k.Urls.FirstOrDefault()}");
            }

            request.AppendLine().AppendLine($"## {issue.Title} (untrusted text; links are in square brackets)").AppendLine(text);

            var result = await this.ai.FindProjectsAsync(request.ToString(), ct);
            var projects = result.Error == null ? ClaudeIssueService.ParseProjects(result.Json) : null;
            if (projects == null)
            {
                var error = result.Error ?? "The answer could not be read";
                Console.WriteLine($"{issue.Title}: failed, will try again next run. {error}");
                await this.SaveAsync(issue, result, request.ToString(), "Newsletter: AI call failed", null, error, ct);
                return (-1, 0);
            }

            var added = new List<string>();
            var skipped = new List<string>();
            foreach (var p in projects)
            {
                var reason = ProjectFilter.SkipReason(p, keys, known)
                    ?? (added.Count >= this.options.MaxPerIssue ? "over the limit for one issue" : null);
                if (reason != null)
                {
                    skipped.Add($"{p.Name} ({reason})");
                    continue;
                }

                var submission = ProjectFilter.ToSubmission(p, issue, links);
                added.Add($"{submission.Name} ({submission.Link})");

                // The same project picked twice in one answer is submitted once.
                known.Add(new KnownSite("picked twice in this issue", submission.Name, new[] { submission.Link }));
                if (!this.options.DryRun)
                {
                    this.db.Submissions.Add(submission);
                }
            }

            var summary = $"Submitted: {(added.Count == 0 ? "none" : string.Join("; ", added))}. Skipped: {(skipped.Count == 0 ? "none" : string.Join("; ", skipped))}.";
            Console.WriteLine($"{issue.Title}{(this.options.DryRun ? " [dry run, nothing saved]" : string.Empty)}: {summary}");
            await this.SaveAsync(issue, result, request.ToString(), $"Newsletter: {added.Count} submitted, {skipped.Count} skipped", summary, null, ct);
            return (added.Count, skipped.Count);
        }

        /// <summary>All listings (removed ones too) and every submission that was sent, whatever became of it.</summary>
        /// <remarks>A dry run of an old issue only knows what was there when it came out, so it shows what the job would have done then.</remarks>
        private async Task<List<KnownSite>> KnownSitesAsync(DateTime asOfUtc, CancellationToken ct)
        {
            static string[] Urls(params string?[] urls) => urls.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!).ToArray();

            var listings = await this.db.DirectoryEntries.AsNoTracking()
                .Where(e => e.CreateDate <= asOfUtc)
                .Select(e => new { e.DirectoryEntryId, e.Name, e.Link, e.Link2, e.Link3, e.SourceCodeLink, e.DirectoryStatus })
                .ToListAsync(ct);
            var submissions = await this.db.Submissions.AsNoTracking()
                .Where(s => s.SubmissionStatus != SubmissionStatus.Preview && s.CreateDate <= asOfUtc)
                .Select(s => new { s.SubmissionId, s.Name, s.Link, s.Link2, s.Link3, s.SourceCodeLink, s.SubmissionStatus })
                .ToListAsync(ct);

            return listings.Select(e => new KnownSite($"listing #{e.DirectoryEntryId}, {e.DirectoryStatus}", e.Name, Urls(e.Link, e.Link2, e.Link3, e.SourceCodeLink)))
                .Concat(submissions.Select(s => new KnownSite($"submission #{s.SubmissionId}, {s.SubmissionStatus}", s.Name, Urls(s.Link, s.Link2, s.Link3, s.SourceCodeLink))))
                .ToList();
        }

        private async Task SaveAsync(NewsletterIssue issue, IssueAiResult result, string request, string outcome, string? summary, string? error, CancellationToken ct)
        {
            if (this.options.DryRun)
            {
                return;
            }

            this.db.AiCallLogs.Add(new AiCallLog
            {
                CreatedUtc = DateTime.UtcNow,
                Feature = AiCallLog.FeatureNewsletterWatch,
                SubjectName = Subject(issue),
                Model = ProjectFilter.Cut(result.Model, 100),
                Attempts = result.Attempts,
                HttpStatus = result.HttpStatus,
                DurationMs = result.DurationMs,
                InputTokens = result.InputTokens,
                OutputTokens = result.OutputTokens,
                StopReason = result.StopReason,
                Summary = summary,
                Outcome = outcome,
                Error = error,
                SystemPromptChars = result.SystemPromptChars,
                RequestText = request,
                ResponseText = result.Json,
            });
            await this.db.SaveChangesAsync(ct);
        }
    }
}
