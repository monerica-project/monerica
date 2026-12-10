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
    /// <summary>What was read from one listing's site in this run.</summary>
    public sealed record SiteReading(bool Readable, IReadOnlyList<string> Pages, IReadOnlyList<string> Sentences, string? Problem);
}
