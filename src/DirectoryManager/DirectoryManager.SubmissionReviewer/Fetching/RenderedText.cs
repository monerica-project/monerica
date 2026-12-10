using System.Diagnostics;
using System.Net;
using System.Text.Json;
using DirectoryManager.SubmissionReviewer.Review;
using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Fetching
{
    /// <summary>What a real browser showed for a page.</summary>
    public sealed record RenderedText(string? Title, string Text);
}
