using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;

namespace DirectoryManager.SubmissionReviewer.Review
{
    /// <summary>Directory data the instructions need: valid subcategories, tag names, and style examples.</summary>
    public sealed record ReviewContext(IReadOnlyList<string> SubcategoryNames, IReadOnlyList<string> TagNames, IReadOnlyList<string> StyleExamples)
    {
        /// <summary>Payment processor names the directory knows.</summary>
        public IReadOnlyList<string> ProcessorNames { get; init; } = Array.Empty<string>();
    }
}
