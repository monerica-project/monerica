using System.Text;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.SubmissionReviewer.Fetching;
using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Review
{
    /// <summary>The listing a submission edits, as it is live now.</summary>
    public sealed record CurrentListing(
        int Id,
        string Name,
        string Link,
        string? Description,
        string? Note,
        string Subcategory,
        string Status,
        string? KycPolicy,
        string? CountryCode);
}
