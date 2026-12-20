using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Tests.RepositoriesTests.ImplementationsTests
{
    /// <summary>
    /// The two counts behind the review form's queue-flood limits: one waiting review per key, and
    /// a few waiting reviews per listing per day.
    /// </summary>
    public class ReviewQueueFloodTests
    {
        private const string KeyA = "AAAABBBBCCCCDDDDEEEEFFFF0000111122223333";
        private const string KeyB = "1111222233334444555566667777888899990000";
        private static readonly DateTime Now = new(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task HasWaiting_IsTrueOnlyForPendingOrFlaggedReviewsOfThatKey()
        {
            using var context = NewContext();
            Add(context, 1, KeyA, ReviewModerationStatus.Approved, Now);
            Add(context, 1, KeyA, ReviewModerationStatus.Rejected, Now);
            Add(context, 1, KeyB, ReviewModerationStatus.Flagged, Now);
            await context.SaveChangesAsync();
            var repo = new DirectoryEntryReviewRepository(context);

            Assert.False(await repo.HasWaitingByAuthorFingerprintAsync(KeyA));
            Assert.True(await repo.HasWaitingByAuthorFingerprintAsync(KeyB));
            Assert.False(await repo.HasWaitingByAuthorFingerprintAsync("  "));

            Add(context, 2, KeyA, ReviewModerationStatus.Pending, Now);
            await context.SaveChangesAsync();
            Assert.True(await repo.HasWaitingByAuthorFingerprintAsync(KeyA));
        }

        [Fact]
        public async Task CountWaitingForEntry_CountsOnlyThatListingsRecentWaitingReviews()
        {
            using var context = NewContext();
            Add(context, 1, KeyA, ReviewModerationStatus.Pending, Now);
            Add(context, 1, KeyB, ReviewModerationStatus.Flagged, Now.AddHours(-2));
            Add(context, 1, KeyB, ReviewModerationStatus.Pending, Now.AddDays(-3)); // too old
            Add(context, 1, KeyB, ReviewModerationStatus.Approved, Now);            // not waiting
            Add(context, 1, KeyB, ReviewModerationStatus.Rejected, Now);            // not waiting
            Add(context, 2, KeyB, ReviewModerationStatus.Pending, Now);             // other listing
            await context.SaveChangesAsync();
            var repo = new DirectoryEntryReviewRepository(context);

            Assert.Equal(2, await repo.CountWaitingForEntrySinceAsync(1, Now.AddHours(-24)));
            Assert.Equal(1, await repo.CountWaitingForEntrySinceAsync(2, Now.AddHours(-24)));
            Assert.Equal(0, await repo.CountWaitingForEntrySinceAsync(3, Now.AddHours(-24)));
        }

        private static void Add(ApplicationDbContext context, int entryId, string fingerprint, ReviewModerationStatus status, DateTime created) =>
            context.DirectoryEntryReviews.Add(new DirectoryEntryReview
            {
                DirectoryEntryId = entryId,
                AuthorFingerprint = fingerprint,
                Body = "A review body long enough to be a real review for this test.",
                RejectionReason = string.Empty,
                Rating = 4,
                ModerationStatus = status,
                CreateDate = created,
                CreatedByUserId = "automated",
            });

        private static ApplicationDbContext NewContext() =>
            new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"review-flood-{Guid.NewGuid():N}").Options);
    }
}
