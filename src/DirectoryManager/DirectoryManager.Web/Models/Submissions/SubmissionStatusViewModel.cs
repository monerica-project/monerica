using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Models.Submissions
{
    // Backs the submitter's own status page at /submission/status/{token}.
    public class SubmissionStatusViewModel
    {
        public Guid Token { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Link { get; set; } = string.Empty;

        public DateTime? SubmittedUtc { get; set; }

        required public SubmissionPublicStatus Status { get; set; }

        // Path of the public listing, when the submission was approved and the listing is shown.
        public string? ListingPath { get; set; }

        public bool Paid { get; set; }

        // The draft can be opened from this browser (it was started here).
        public bool CanOpenDraft { get; set; }

        public string StatusUrl { get; set; } = string.Empty;
    }
}
