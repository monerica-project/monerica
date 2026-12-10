using System.Net;
using System.Text.RegularExpressions;

namespace DirectoryManager.SubmissionReviewer.Text
{
    /// <summary>What the dossier needs from one fetched page.</summary>
    public sealed record PageText(string Title, string MetaDescription, string Body, IReadOnlyList<string> PaymentLines);
}
