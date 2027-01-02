using DirectoryManager.DisplayFormatting.Models;

namespace DirectoryManager.Web.Models
{
    public class SubmissionPreviewModel
    {
        /// <summary>Page the submitter gave for the site's KYC policy.</summary>
        public string? KycPolicyUrl { get; set; }

        required public DirectoryEntryViewModel DirectoryEntryViewModel { get; set; }
        public string? NoteToAdmin { get; set; }
        public int SubmissionId { get; set; }

        /// <summary>The draft's public token, used in every link and form on the preview page.</summary>
        public Guid Token { get; set; }
        public string SubcategoryName { get; set; } = string.Empty;

        /// <summary>Path the listing page will have, built from the submitted name (e.g. /site/my-shop).</summary>
        public string ListingPath { get; set; } = string.Empty;

        /// <summary>Path the listing page has today when this is an edit; null for a new listing.</summary>
        public string? CurrentListingPath { get; set; }

        /// <summary>True when an edit changes the name so that the listing page moves to a new address.</summary>
        public bool ListingPathChanges =>
            !string.IsNullOrEmpty(this.CurrentListingPath)
            && !string.Equals(this.CurrentListingPath, this.ListingPath, StringComparison.OrdinalIgnoreCase);
        public List<string> RelatedLinks { get; set; } = new();
    }
}