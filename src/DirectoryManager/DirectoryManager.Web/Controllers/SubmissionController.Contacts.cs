using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DirectoryManager.Web.Controllers
{
    /// <summary>Contact methods (Telegram, SimpleX, a support page, ...) in the submission flow.</summary>
    public partial class SubmissionController
    {
        private IDirectoryEntryContactRepository ContactRepo =>
            this.HttpContext.RequestServices.GetRequiredService<IDirectoryEntryContactRepository>();

        /// <summary>The listing's saved contact methods, in display order.</summary>
        /// <remarks>Includes whatever is still only in the old Email / Messenger / Social columns, so a
        /// form filled from this list never loses them when it is saved.</remarks>
        private async Task<List<ContactItem>> EntryContactsAsync(int directoryEntryId, CancellationToken ct = default)
        {
            var rows = (await this.ContactRepo.GetByDirectoryEntryIdAsync(directoryEntryId, ct))
                .Select(c => new ContactItem { Type = c.ContactType, Value = c.Value, Label = c.Label })
                .ToList();
            var entry = await this.directoryEntryRepository.GetByIdAsync(directoryEntryId);
            return entry == null
                ? rows
                : ContactMethodHelper.Merge(rows, entry.Messenger, entry.Social, entry.Email).Take(ContactMethodHelper.MaxContacts).ToList();
        }

        /// <summary>Cleans form rows and puts a message on the form for each row that is not usable.</summary>
        private static List<ContactItem> ValidateContactRows(IEnumerable<ContactItem>? rows, ModelStateDictionary modelState, string fieldPrefix)
        {
            var cleaned = ContactMethodHelper.Clean(rows, out var problems);
            foreach (var (row, error) in problems)
            {
                modelState.AddModelError($"{fieldPrefix}[{row}].Value", error);
            }

            return cleaned;
        }

        /// <summary>Replaces the listing's contact methods with the approved submission's list.</summary>
        /// <remarks>A submission that says nothing about contacts (see Submission.HasContactsList) changes nothing.</remarks>
        private Task SaveEntryContactsAsync(int directoryEntryId, Submission submission, CancellationToken ct = default) =>
            !submission.HasContactsList
                ? Task.CompletedTask
                : this.ContactRepo.ReplaceAsync(
                    directoryEntryId,
                    submission.Contacts,
                    this.userManager.GetUserId(this.User) ?? string.Empty,
                    ct);

        /// <summary>True when two contact lists are the same (kind, address and label, in any order).</summary>
        private static bool SameContacts(IEnumerable<ContactItem>? a, IEnumerable<ContactItem>? b)
        {
            static HashSet<string> Keys(IEnumerable<ContactItem>? list) =>
                ContactMethodHelper.Clean(list, out _).Select(ContactMethodHelper.Describe).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Keys(a).SetEquals(Keys(b));
        }
    }
}
