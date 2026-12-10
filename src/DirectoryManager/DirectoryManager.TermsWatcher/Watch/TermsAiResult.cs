using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DirectoryManager.Data.Enums;

namespace DirectoryManager.TermsWatcher.Watch
{
    public sealed record TermsAiResult(string? Json, string Model, int InputTokens, int OutputTokens, string? Error, bool OutOfCredit)
    {
        public int Attempts { get; init; }

        public int? HttpStatus { get; init; }

        public int DurationMs { get; init; }

        public string? StopReason { get; init; }

        public int SystemPromptChars { get; init; }
    }
}
