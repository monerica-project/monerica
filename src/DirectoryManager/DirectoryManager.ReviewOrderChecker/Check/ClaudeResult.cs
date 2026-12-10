using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DirectoryManager.Data.Enums;

namespace DirectoryManager.ReviewOrderChecker.Check
{
    public sealed record ClaudeResult(string? Json, string Model, int InputTokens, int OutputTokens, string? Error, bool Transient)
    {
        public int Attempts { get; init; }

        public int? HttpStatus { get; init; }

        public int DurationMs { get; init; }

        public string? StopReason { get; init; }

        public string? RequestText { get; init; }

        public int SystemPromptChars { get; init; }
    }
}
