using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;

namespace DirectoryManager.SubmissionReviewer.Review
{
    public sealed record ClaudeResult(string? Json, string Model, int InputTokens, int OutputTokens, string? Error, bool Transient)
    {
        /// <summary>HTTP attempts made for this call (retries included).</summary>
        public int Attempts { get; init; }

        /// <summary>Last HTTP status received; null when no response arrived.</summary>
        public int? HttpStatus { get; init; }

        /// <summary>Wall-clock time for the whole call, retries included.</summary>
        public int DurationMs { get; init; }

        public string? StopReason { get; init; }

        /// <summary>The user message that was sent.</summary>
        public string? RequestText { get; init; }

        public int SystemPromptChars { get; init; }
    }
}
