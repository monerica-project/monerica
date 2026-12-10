using System.Text.RegularExpressions;
using DirectoryManager.Data.Models;
using DirectoryManager.SubmissionReviewer.Fetching;
using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Review
{
    /// <summary>An existing listing, reduced to what duplicate checks need.</summary>
    public sealed record ExistingListing(int Id, string Name, string Link, string? Link2, string? Link3, bool IsRemoved);
}
