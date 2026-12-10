using System.Net;
using System.Text.RegularExpressions;

namespace DirectoryManager.SubmissionReviewer.Text
{
    /// <summary>A link on a page: absolute URL and its visible text.</summary>
    public sealed record PageLink(string Url, string Text);
}
