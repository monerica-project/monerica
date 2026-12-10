using System.Diagnostics;
using System.Text.Json;

namespace DirectoryManager.ReviewOrderChecker.Check
{
    public sealed record RenderedPage(
        bool Ok, string? FinalUrl, int? Status, string? Title, string Text, IReadOnlyList<string> Inputs, string? FillResult, string? Error, byte[]? Screenshot);
}
