using System.Text.RegularExpressions;
using DirectoryManager.Data.Models;
using DirectoryManager.SubmissionReviewer.Fetching;
using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Review
{
    public sealed record PrefilterDecision(PrefilterOutcome Outcome, string Reason)
    {
        public override string ToString() => $"{this.Outcome}: {this.Reason}";
    }
}
