using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Fields of an existing listing that a public "suggest an edit" must never change, and the
    /// changes an admin must look at twice before approving. A listing's PGP key is its owner's
    /// identity (owner replies signed with it publish automatically), and its status (Verified,
    /// Scam, ...) and KYC policy label are the directory's decisions, so public edits keep them as they are.
    /// </summary>
    public static class SubmissionProtectedFields
    {
        /// <summary>True when a listing is hidden only because it was removed, so a new submission may ask for it back.</summary>
        /// <returns>True for a Removed listing; false for every other status and for null.</returns>
        public static bool ShouldReadmit(DirectoryEntry? entry) =>
            entry != null && entry.DirectoryStatus == DirectoryStatus.Removed;

        /// <summary>Keep the listing's current status, KYC policy label and (if it has one) its PGP key.</summary>
        public static void KeepProtected(Submission submission, DirectoryEntry entry)
        {
            submission.DirectoryStatus = entry.DirectoryStatus;
            submission.KycPolicy = entry.KycPolicy;
            if (!string.IsNullOrWhiteSpace(entry.PgpKey))
            {
                submission.PgpKey = entry.PgpKey;
            }
        }

        /// <summary>Human-readable list of sensitive changes this submission would make to the listing.</summary>
        /// <param name="entryContacts">The listing's saved contact methods; pass them so a changed contact is caught.</param>
        public static List<string> SensitiveChanges(DirectoryEntry entry, Submission submission, IReadOnlyList<ContactItem>? entryContacts = null)
        {
            var changes = new List<string>();

            // Contact methods: a swapped Telegram or support link is how a listing gets hijacked.
            if (entryContacts != null && submission.HasContactsList)
            {
                var currentContacts = entryContacts.Select(DirectoryManager.Data.Helpers.ContactMethodHelper.Describe).ToList();
                var proposedContacts = submission.Contacts.Select(DirectoryManager.Data.Helpers.ContactMethodHelper.Describe).ToList();
                foreach (var added in proposedContacts.Where(x => !currentContacts.Contains(x, StringComparer.OrdinalIgnoreCase)))
                {
                    changes.Add("Contact is added: " + added);
                }

                foreach (var removed in currentContacts.Where(x => !proposedContacts.Contains(x, StringComparer.OrdinalIgnoreCase)))
                {
                    changes.Add("Contact is removed: " + removed);
                }
            }

            if (!SameUrl(entry.Link, submission.Link))
            {
                changes.Add($"Main link changes from {entry.Link} to {submission.Link}");
            }

            if (!SameContactColumn(entry.Email, submission.Email, entryContacts, submission))
            {
                changes.Add("Contact email changes");
            }

            // Every place a visitor could be sent or told to make contact. A swapped onion address,
            // support handle or proof page is how a listing gets turned into a phishing page, so
            // none of these may ride through a one-click approval.
            AddIfChanged(changes, "Link 2 (onion)", entry.Link2, submission.Link2, url: true);
            AddIfChanged(changes, "Link 3 (I2P)", entry.Link3, submission.Link3, url: true);
            AddIfChanged(changes, "Proof link", entry.ProofLink, submission.ProofLink, url: true);
            AddIfChanged(changes, "Video link", entry.VideoLink, submission.VideoLink, url: true);
            AddIfChanged(changes, "Source code link", entry.SourceCodeLink, submission.SourceCodeLink, url: true);
            if (!SameContactColumn(entry.Messenger, submission.Messenger, entryContacts, submission))
            {
                AddIfChanged(changes, "Messenger contact", entry.Messenger, submission.Messenger, url: false);
            }

            if (!SameContactColumn(entry.Social, submission.Social, entryContacts, submission))
            {
                AddIfChanged(changes, "Social contact", entry.Social, submission.Social, url: false);
            }

            var oldKey = NormalizeKey(entry.PgpKey);
            var newKey = NormalizeKey(submission.PgpKey);
            if (oldKey != newKey)
            {
                changes.Add(oldKey.Length == 0 ? "PGP key is added"
                    : newKey.Length == 0 ? "PGP key is REMOVED"
                    : "PGP key is REPLACED with a different key (the owner's identity)");
            }

            if (submission.DirectoryStatus is DirectoryStatus proposed
                && proposed != DirectoryStatus.Unknown
                && proposed != entry.DirectoryStatus)
            {
                changes.Add($"Status changes from {entry.DirectoryStatus} to {proposed}");
            }

            return changes;
        }

        /// <summary>
        /// True when an old Email / Messenger / Social column would not change who can be contacted.
        /// Those columns are a copy of the contact list and can be out of date, so a copy that only
        /// catches up with the listing's own list is not a change. Any address that is new to the
        /// listing, or that the submission no longer has, still counts as one.
        /// </summary>
        /// <param name="entryContacts">The listing's contact list; null compares the two columns as text.</param>
        public static bool SameContactColumn(string? current, string? proposed, IReadOnlyList<ContactItem>? entryContacts, Submission submission)
        {
            if (string.Equals((current ?? string.Empty).Trim(), (proposed ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (entryContacts == null)
            {
                return false;
            }

            var currentAddresses = Addresses(current);
            var proposedAddresses = Addresses(proposed);
            var onListing = currentAddresses.Concat(entryContacts.SelectMany(c => Addresses(c.Value))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var inSubmission = proposedAddresses.Concat(submission.Contacts.SelectMany(c => Addresses(c.Value))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return proposedAddresses.All(onListing.Contains) && currentAddresses.All(inSubmission.Contains);
        }

        private static List<string> Addresses(string? text) =>
            (text ?? string.Empty)
                .Split(new[] { ' ', ',', ';', '\n', '\r', '\t', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.TrimEnd('/'))
                .ToList();

        private static void AddIfChanged(List<string> changes, string label, string? current, string? proposed, bool url)
        {
            bool same = url
                ? SameUrl(current, proposed)
                : string.Equals((current ?? string.Empty).Trim(), (proposed ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
            if (!same)
            {
                changes.Add(string.IsNullOrWhiteSpace(current)
                    ? $"{label} is added: {proposed}"
                    : string.IsNullOrWhiteSpace(proposed) ? $"{label} is removed (was {current})"
                    : $"{label} changes from {current} to {proposed}");
            }
        }

        private static bool SameUrl(string? a, string? b)
        {
            static string N(string? u) => (u ?? string.Empty).Trim().TrimEnd('/').ToLowerInvariant();
            return N(a) == N(b);
        }

        private static string NormalizeKey(string? key) =>
            string.Join("\n", (key ?? string.Empty).Replace("\r", string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
    }
}
