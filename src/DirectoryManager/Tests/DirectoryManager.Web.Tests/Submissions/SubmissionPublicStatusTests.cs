using DirectoryManager.Data.Enums;
using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Tests.Submissions
{
    public class SubmissionPublicStatusTests
    {
        [Fact]
        public void DraftIsNotSentYet() =>
            Assert.Equal("Not sent yet", SubmissionPublicStatus.Describe(SubmissionStatus.Preview, false, false).Label);

        [Fact]
        public void PendingIsWaiting()
        {
            var s = SubmissionPublicStatus.Describe(SubmissionStatus.Pending, false, false);
            Assert.Equal("Waiting for review", s.Label);
            Assert.Equal(SubmissionPublicStatus.ToneWaiting, s.Tone);
        }

        [Fact]
        public void ApprovedRemovalSaysTheListingWasRemoved()
        {
            var s = SubmissionPublicStatus.Describe(SubmissionStatus.Approved, askedForRemoval: true, listingIsPublic: false);
            Assert.Equal(SubmissionPublicStatus.ToneGood, s.Tone);
            Assert.Contains("removed", s.Message);
        }

        [Theory]
        [InlineData(SubmissionStatus.Rejected)]
        [InlineData(SubmissionStatus.Removed)]
        [InlineData(SubmissionStatus.Spam)]
        public void EveryRefusalReadsTheSameAndGivesNoReason(SubmissionStatus status)
        {
            var s = SubmissionPublicStatus.Describe(status, false, false);
            Assert.Equal("Not accepted", s.Label);
            Assert.Equal(SubmissionPublicStatus.ToneBad, s.Tone);
            Assert.DoesNotContain("spam", s.Message, StringComparison.OrdinalIgnoreCase);
        }
    

        [Fact]
        public void RejectedForNotAcceptingMonero_TellsTheSubmitterWhy()
        {
            var s = SubmissionPublicStatus.Describe(SubmissionStatus.Rejected, false, false, "no-monero");
            Assert.Equal("Not accepted", s.Label);
            Assert.Equal(SubmissionPublicStatus.ToneBad, s.Tone);
            Assert.Contains("accepts Monero", s.Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("scam")]
        public void RejectedForAnyOtherReason_GivesNoReason(string? key)
        {
            var s = SubmissionPublicStatus.Describe(SubmissionStatus.Rejected, false, false, key);
            Assert.DoesNotContain("Monero", s.Message);
        }

        [Fact]
        public void SpamIsNeverGivenAReason()
        {
            var s = SubmissionPublicStatus.Describe(SubmissionStatus.Spam, false, false, "no-monero");
            Assert.DoesNotContain("Monero", s.Message);
        }
    }
}
