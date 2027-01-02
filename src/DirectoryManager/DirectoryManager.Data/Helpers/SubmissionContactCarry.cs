using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Helpers
{
    /// <summary>
    /// Contact methods live in their own table, so copying a listing's columns onto a submission
    /// leaves them behind. Without this, a submission made by a background job proposed only the
    /// contacts found in the old Email / Messenger / Social columns, and approving it removed the rest.
    /// </summary>
    public static class SubmissionContactCarry
    {
        /// <summary>
        /// Gives an edit that says nothing about contacts the listing's current ones, plus any
        /// address proposed in the submission's own columns. Anything else is left as it is.
        /// </summary>
        public static async Task FillFromListingAsync(IApplicationDbContext db, Submission submission, CancellationToken ct = default)
        {
            if (submission.HasContactsList || submission.DirectoryEntryId is not int entryId)
            {
                return;
            }

            var rows = await db.DirectoryEntryContacts.AsNoTracking()
                .Where(c => c.DirectoryEntryId == entryId)
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.DirectoryEntryContactId)
                .Select(c => new ContactItem { Type = c.ContactType, Value = c.Value, Label = c.Label })
                .ToListAsync(ct);
            Fill(submission, rows);
        }

        /// <summary>The same, with the listing's contacts already loaded.</summary>
        public static void Fill(Submission submission, IEnumerable<ContactItem> listingContacts)
        {
            if (submission.HasContactsList || submission.DirectoryEntryId == null)
            {
                return;
            }

            submission.Contacts = ContactMethodHelper
                .Merge(listingContacts, submission.Messenger, submission.Social, submission.Email)
                .Take(ContactMethodHelper.MaxContacts)
                .ToList();
        }
    }
}
