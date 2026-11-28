using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Tests.Helpers
{
    /// <summary>Contact methods on a submission: what counts as a change to a listing, and what is left alone.</summary>
    public class ContactChangesTests
    {
        private static readonly List<ContactItem> Listing = new ()
        {
            new () { Type = ContactType.Telegram, Value = "https://t.me/realshop" },
            new () { Type = ContactType.Discord, Value = "https://shop.example/support" },
        };

        private static DirectoryEntry Entry() => new () { DirectoryEntryId = 7, Name = "Shop", DirectoryEntryKey = "shop", Link = "https://shop.example/", DirectoryStatus = DirectoryStatus.Admitted };

        private static Submission Edit(List<ContactItem>? contacts)
        {
            var s = new Submission { DirectoryEntryId = 7, Name = "Shop", Link = "https://shop.example/" };
            if (contacts != null)
            {
                s.Contacts = contacts;
            }

            return s;
        }

        [Fact]
        public void SwappedContact_IsASensitiveChange()
        {
            var edit = Edit(new List<ContactItem>
            {
                new () { Type = ContactType.Telegram, Value = "@fakeshop" },
                new () { Type = ContactType.Discord, Value = "https://shop.example/support" },
            });
            var changes = SubmissionProtectedFields.SensitiveChanges(Entry(), edit, Listing);
            Assert.Contains(changes, c => c.StartsWith("Contact is added: Telegram: https://t.me/fakeshop", StringComparison.Ordinal));
            Assert.Contains(changes, c => c.StartsWith("Contact is removed: Telegram: https://t.me/realshop", StringComparison.Ordinal));
        }

        [Fact]
        public void SameContacts_AreNotAChange()
        {
            var changes = SubmissionProtectedFields.SensitiveChanges(Entry(), Edit(Listing.ToList()), Listing);
            Assert.DoesNotContain(changes, c => c.StartsWith("Contact", StringComparison.Ordinal) && !c.StartsWith("Contact email", StringComparison.Ordinal));
        }

        [Fact]
        public void SubmissionThatSaysNothingAboutContacts_ChangesNothing()
        {
            // Older and automated submissions carry no contact list: the listing's contacts stay.
            var silent = Edit(null);
            Assert.False(silent.HasContactsList);
            Assert.DoesNotContain(SubmissionProtectedFields.SensitiveChanges(Entry(), silent, Listing), c => c.StartsWith("Contact is", StringComparison.Ordinal));
            Assert.DoesNotContain("Contact methods", ModelComparisonHelpers.CompareEntries(Entry(), silent, entryContacts: Listing), StringComparison.Ordinal);
        }

        [Fact]
        public void EmptyList_MeansRemoveThemAll_AndShowsInTheComparison()
        {
            var cleared = Edit(new List<ContactItem>());
            Assert.True(cleared.HasContactsList);
            var diff = ModelComparisonHelpers.CompareEntries(Entry(), cleared, entryContacts: Listing);
            Assert.Contains("Contact methods", diff, StringComparison.Ordinal);
            Assert.Contains("https://t.me/realshop", diff, StringComparison.Ordinal);
        }

        [Fact]
        public void ContactList_SurvivesStorageOnTheSubmission_AndDropsBadRows()
        {
            var s = Edit(new List<ContactItem>
            {
                new () { Type = ContactType.X, Value = "@shop", Label = "News" },
                new () { Type = ContactType.Email, Value = "not-an-email" },
            });
            var back = Assert.Single(s.Contacts);
            Assert.Equal("https://x.com/shop", back.Value);
            Assert.Equal("News", back.Label);
        }
    }
}
