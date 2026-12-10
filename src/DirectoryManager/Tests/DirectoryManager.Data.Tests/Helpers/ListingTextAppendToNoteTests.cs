using DirectoryManager.Data.Helpers;

namespace DirectoryManager.Data.Tests.Helpers
{
    public class ListingTextAppendToNoteTests
    {
        private const string Reason = "site offline (clearnet link offline)";

        [Fact]
        public void EmptyNote_ReturnsReason()
        {
            Assert.Equal(Reason, ListingText.AppendToNote(null, Reason));
            Assert.Equal(Reason, ListingText.AppendToNote("   ", Reason));
        }

        [Fact]
        public void ShortNote_AppendsWithSeparator()
        {
            Assert.Equal("Accepts XMR only | " + Reason, ListingText.AppendToNote("Accepts XMR only", Reason));
        }

        [Fact]
        public void NoteAlreadyHasReason_IsUnchanged()
        {
            var note = "Slow support | " + Reason;
            Assert.Equal(note, ListingText.AppendToNote(note, Reason));
        }

        [Fact]
        public void LongNote_StaysWithinLimitAndKeepsReasonWhole()
        {
            var note = string.Join(" ", Enumerable.Repeat("words of an existing note", 12)).Trim();
            Assert.True(note.Length + 3 + Reason.Length > ListingText.NoteMaxLength);

            var result = ListingText.AppendToNote(note, Reason);

            Assert.True(result.Length <= ListingText.NoteMaxLength, $"length {result.Length}");
            Assert.EndsWith("… | " + Reason, result);
            Assert.StartsWith("words of an existing note", result);
            Assert.DoesNotContain("  ", result);
        }

        [Fact]
        public void NoteAtLimit_StillGetsWholeReason()
        {
            var note = new string('x', ListingText.NoteMaxLength);
            var result = ListingText.AppendToNote(note, Reason);

            Assert.True(result.Length <= ListingText.NoteMaxLength);
            Assert.EndsWith(" | " + Reason, result);
        }

        [Fact]
        public void LongNoteWithReasonInside_IsCutToLimit()
        {
            var note = new string('y', 300) + " " + Reason;
            Assert.True(ListingText.AppendToNote(note, Reason).Length <= ListingText.NoteMaxLength);
        }
    }
}
