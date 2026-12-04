using DirectoryManager.DisplayFormatting.Models;

namespace DirectoryManager.Web.Models
{
    public class SubmissionPreviewModel
    {
        required public DirectoryEntryViewModel DirectoryEntryViewModel { get; set; }
        public string? NoteToAdmin { get; set; }
        public int SubmissionId { get; set; }

        /// <summary>The draft's public token, used in every link and form on the preview page.</summary>
        public Guid Token { get; set; }
        public string SubcategoryName { get; set; } = string.Empty;
        public List<string> RelatedLinks { get; set; } = new ();
    }
}