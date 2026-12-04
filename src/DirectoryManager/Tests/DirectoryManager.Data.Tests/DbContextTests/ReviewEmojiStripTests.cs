using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Models.Reviews;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Tests.DbContextTests
{
    // No emojis in reviews or replies, however they are saved: the DbContext strips them.
    public class ReviewEmojiStripTests
    {
        [Fact]
        public async Task NewReview_HasEmojiStripped_FromTitleBodyAndOrderNote()
        {
            using var db = NewContext();
            db.DirectoryEntryReviews.Add(new DirectoryEntryReview
            {
                DirectoryEntryId = 1,
                AuthorFingerprint = "usr:x",
                CreatedByUserId = "x",
                Title = "Great 🚀 card",
                Body = "Seamless experience.\nHighly recommended 💯",
                OrderProofContext = "order ✅ 123",
                DisplayName = "signed name 😀",
            });
            await db.SaveChangesAsync();

            var r = await db.DirectoryEntryReviews.SingleAsync();
            Assert.Equal("Great card", r.Title);
            Assert.Equal("Seamless experience.\nHighly recommended", r.Body);
            Assert.Equal("order 123", r.OrderProofContext);
            Assert.Equal("signed name 😀", r.DisplayName); // PGP-signed: never altered
        }

        [Fact]
        public async Task EditedReviewAndReply_AreStrippedToo()
        {
            using var db = NewContext();
            var review = new DirectoryEntryReview { DirectoryEntryId = 1, AuthorFingerprint = "usr:x", CreatedByUserId = "x", Body = "ok" };
            db.DirectoryEntryReviews.Add(review);
            await db.SaveChangesAsync();

            review.Body = "now with 👍🏽 thumbs";
            db.DirectoryEntryReviewComments.Add(new DirectoryEntryReviewComment
            {
                DirectoryEntryReviewId = review.DirectoryEntryReviewId,
                AuthorFingerprint = "usr:y",
                CreatedByUserId = "y",
                Body = "Thanks ❤️ for the review",
            });
            await db.SaveChangesAsync();

            Assert.Equal("now with thumbs", (await db.DirectoryEntryReviews.SingleAsync()).Body);
            Assert.Equal("Thanks for the review", (await db.DirectoryEntryReviewComments.SingleAsync()).Body);
        }

        private static ApplicationDbContext NewContext() =>
            new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"emoji-{Guid.NewGuid():N}").Options);
    }
}
