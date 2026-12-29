namespace DirectoryManager.NewsletterWatcher.Watch
{
    public sealed class NewsletterOptions
    {
        public string NewsletterName { get; set; } = "The Monero Moon";

        public string FeedUrl { get; set; } = "https://www.themoneromoon.com/feed";

        // Issues published up to this moment are never read. Issue 92 (2026-12-29) was entered by hand.
        public DateTime StartAfterUtc { get; set; } = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

        public string Model { get; set; } = "claude-sonnet-5-5";

        public int MaxTokens { get; set; } = 4000;

        public int MaxApiAttempts { get; set; } = 3;

        // Most submissions one issue may create, whatever the issue or the AI says.
        public int MaxPerIssue { get; set; } = 15;

        // Bill protection: one AI call per issue, at most this many issues per run, and an issue
        // that keeps failing is given up on after this many failed runs.
        public int MaxIssuesPerRun { get; set; } = 3;

        public int MaxFailedRunsPerIssue { get; set; } = 5;

        public int MaxIssueChars { get; set; } = 60000;

        public string UserAgent { get; set; } = "MonericaBot/1.0 (+https://monerica.com)";

        public string ApiKey { get; set; } = string.Empty;

        public string BaseUrl { get; set; } = "https://api.anthropic.com/";

        /// <summary>Print what would be submitted and save nothing (--dry-run).</summary>
        public bool DryRun { get; set; }

        /// <summary>Read only the issue whose address ends with this text, even an old one (--issue).</summary>
        public string? OnlyIssue { get; set; }
    }
}
