namespace DirectoryManager.NewsletterWatcher.Watch
{
    public sealed record IssueAiResult(string? Json, string Model, int InputTokens, int OutputTokens, string? Error)
    {
        public int Attempts { get; init; }

        public int? HttpStatus { get; init; }

        public int DurationMs { get; init; }

        public string? StopReason { get; init; }

        public int SystemPromptChars { get; init; }
    }
}
