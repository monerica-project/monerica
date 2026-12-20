using System.Net;
using System.Net.Sockets;
using System.Text;
using DirectoryManager.SubmissionReviewer.Review;
using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Fetching
{
    /// <summary>Result of fetching one page.</summary>
    public sealed record FetchResult(
        string Url,
        bool Reachable,
        int? StatusCode,
        string? Html,
        string? Error,
        Uri? FinalUri)
    {
        /// <summary>The site answered but refuses bots (Cloudflare, rate limits): reachable, just unreadable.</summary>
        /// <summary>The response's Onion-Location header, when the site sent one.</summary>
        public string? OnionLocation { get; init; }

        public bool Blocked => this.StatusCode is 401 or 403 or 429 or 503;
    }
}
