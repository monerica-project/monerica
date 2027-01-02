using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Tests.Helpers
{
    public class SubmissionProtectedFieldsTests
    {
        private const string Key = "-----BEGIN PGP PUBLIC KEY BLOCK-----\nAAAA\n-----END PGP PUBLIC KEY BLOCK-----";

        private static DirectoryEntry Entry() => new DirectoryEntry
        {
            Name = "x", DirectoryEntryKey = "x", Link = "https://xmr2cex.com", Email = "a@b.c", PgpKey = Key, DirectoryStatus = DirectoryStatus.Verified,
        };

        [Fact]
        public void KeepProtected_PublicEditCannotSetScamOrSwapKey()
        {
            var sub = new Submission { DirectoryStatus = DirectoryStatus.Scam, PgpKey = "attacker key" };
            SubmissionProtectedFields.KeepProtected(sub, Entry());
            Assert.Equal(DirectoryStatus.Verified, sub.DirectoryStatus);
            Assert.Equal(Key, sub.PgpKey);
        }

        [Fact]
        public void KeepProtected_PublicEditCannotSetTheKycLabel()
        {
            var entry = Entry();
            entry.KycPolicy = KycPolicy.ShotgunKyc;
            var sub = new Submission { KycPolicy = KycPolicy.GuaranteedNoKyc, KycPolicyUrl = "https://xmr2cex.com/terms" };
            SubmissionProtectedFields.KeepProtected(sub, entry);
            Assert.Equal(KycPolicy.ShotgunKyc, sub.KycPolicy);
            Assert.Equal("https://xmr2cex.com/terms", sub.KycPolicyUrl);
        }

        [Fact]
        public void KeepProtected_PublicEditCannotClearKey()
        {
            var sub = new Submission { PgpKey = string.Empty };
            SubmissionProtectedFields.KeepProtected(sub, Entry());
            Assert.Equal(Key, sub.PgpKey);
        }

        [Fact]
        public void KeepProtected_ListingWithoutKeyMayGetOne()
        {
            var entry = Entry();
            entry.PgpKey = null;
            var sub = new Submission { PgpKey = "new key" };
            SubmissionProtectedFields.KeepProtected(sub, entry);
            Assert.Equal("new key", sub.PgpKey);
        }

        [Theory]
        [InlineData(DirectoryStatus.Removed, true)]
        [InlineData(DirectoryStatus.Admitted, false)]
        [InlineData(DirectoryStatus.Verified, false)]
        [InlineData(DirectoryStatus.Scam, false)]
        [InlineData(DirectoryStatus.Questionable, false)]
        public void ShouldReadmit_OnlyForRemovedListings(DirectoryStatus status, bool expected)
        {
            var entry = Entry();
            entry.DirectoryStatus = status;
            Assert.Equal(expected, SubmissionProtectedFields.ShouldReadmit(entry));
            Assert.False(SubmissionProtectedFields.ShouldReadmit(null));
        }

        [Fact]
        public void ResubmittedRemovedListing_ProposesAdmitted_AndTheReviewerIsTold()
        {
            var entry = Entry();
            entry.DirectoryStatus = DirectoryStatus.Removed;
            var sub = new Submission { Link = entry.Link, Email = entry.Email, PgpKey = entry.PgpKey };

            // What the submit flow does for a public resubmission: keep protected fields, then lift Removed.
            SubmissionProtectedFields.KeepProtected(sub, entry);
            Assert.Equal(DirectoryStatus.Removed, sub.DirectoryStatus);
            if (SubmissionProtectedFields.ShouldReadmit(entry))
            {
                sub.DirectoryStatus = DirectoryStatus.Admitted;
            }

            var changes = SubmissionProtectedFields.SensitiveChanges(entry, sub);
            Assert.Contains(changes, c => c.Contains("Removed") && c.Contains("Admitted"));
        }

        [Fact]
        public void SensitiveChanges_FlagsLinkEmailKeyAndStatus()
        {
            var sub = new Submission
            {
                Link = "https://example.org/", Email = "probe@example.org", PgpKey = "other", DirectoryStatus = DirectoryStatus.Scam,
            };
            var changes = SubmissionProtectedFields.SensitiveChanges(Entry(), sub);
            Assert.Equal(4, changes.Count);
            Assert.Contains(changes, c => c.Contains("REPLACED"));
            Assert.Contains(changes, c => c.Contains("Scam"));
        }

        [Fact]
        public void OldContactColumns_CatchingUpWithTheListingsOwnList_IsNotAChange()
        {
            var (entry, sub, contacts) = StaleColumns();
            Assert.Empty(SubmissionProtectedFields.SensitiveChanges(entry, sub, contacts));
        }

        [Theory]
        [InlineData("https://t.me/shop https://t.me/shopnews https://t.me/imposter")]
        [InlineData("https://t.me/imposter")]
        public void OldContactColumns_WithAnAddressNewToTheListing_AreStillFlagged(string messenger)
        {
            var (entry, sub, contacts) = StaleColumns();
            sub.Messenger = messenger;
            Assert.Contains(SubmissionProtectedFields.SensitiveChanges(entry, sub, contacts), c => c.Contains("imposter"));
        }

        [Fact]
        public void RemovedContact_IsStillFlagged()
        {
            var (entry, sub, contacts) = StaleColumns();
            sub.Contacts = contacts.Take(1).ToList();
            sub.Messenger = "https://t.me/shop";
            Assert.Contains(SubmissionProtectedFields.SensitiveChanges(entry, sub, contacts), c => c.Contains("shopnews"));
        }

        private static (DirectoryEntry Entry, Submission Sub, List<ContactItem> Contacts) StaleColumns()
        {
            var contacts = new List<ContactItem>
            {
                new() { Type = ContactType.Telegram, Value = "https://t.me/shop" },
                new() { Type = ContactType.Telegram, Value = "https://t.me/shopnews" },
            };
            var entry = Entry();
            entry.Messenger = "https://t.me/shopnews";
            var sub = new Submission
            {
                Link = entry.Link, Email = entry.Email, PgpKey = entry.PgpKey, DirectoryStatus = entry.DirectoryStatus,
                Messenger = "https://t.me/shop https://t.me/shopnews", Contacts = contacts,
            };
            return (entry, sub, contacts);
        }

        [Fact]
        public void SensitiveChanges_IgnoresCosmeticDifferences()
        {
            var sub = new Submission
            {
                Link = "https://XMR2CEX.com/", Email = " A@B.C ", PgpKey = Key.Replace("\n", "\r\n") + "\r\n", DirectoryStatus = DirectoryStatus.Unknown,
            };
            Assert.Empty(SubmissionProtectedFields.SensitiveChanges(Entry(), sub));
        }
    }
}
