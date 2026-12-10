using System.Text;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.SubmissionReviewer.Fetching;
using DirectoryManager.SubmissionReviewer.Text;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.TermsWatcher.Watch
{
    public sealed record RunTotals(int Checked, int Baselines, int Unchanged, int Changed, int Flagged, int NotReviewed, int Unreadable, int AiCalls, int Submissions = 0);
}
