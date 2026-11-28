using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Repositories.Implementations;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Services.Implementations;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DirectoryManager.Web.Tests.Services
{
    /// <summary>The site approves a review by itself only when the order check marked it and the text is clean.</summary>
    public class ReviewAutoApproverTests
    {
        private const string CleanBody = "Swapped BTC to XMR for the first time here and it arrived in about twenty minutes. Smooth.";

        [Fact]
        public async Task MarkedCleanReview_IsApproved_Tagged_AndQueuedForPublishing()
        {
            var (sp, db, publish) = Setup();
            var id = await AddReview(db, CleanBody);

            Assert.Equal(1, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions(), NullLogger.Instance, default));

            var r = await db.DirectoryEntryReviews.Include(x => x.ReviewTags).SingleAsync(x => x.DirectoryEntryReviewId == id);
            Assert.Equal(ReviewModerationStatus.Approved, r.ModerationStatus);
            Assert.NotNull(r.AutoApprovedUtc);
            Assert.False(r.AiOrderAutoApprove);

            // Valid Order + $50-200. The "Funds held" suggestion is not applied; the old band is replaced.
            Assert.Equal(new[] { 1, 4 }, r.ReviewTags.Select(t => t.ReviewTagId).OrderBy(i => i));
            Assert.Contains(id, publish.Reviews);
        }

        [Theory]
        [InlineData("Great swap, fast and cheap, would use again. Also buy carding dumps from my shop today.")]
        [InlineData("Great swap, fast and cheap, would use again. Details at https://example.com/my-blog-post here.")]
        public async Task BlockedTermOrLink_StaysPending(string body)
        {
            var (sp, db, publish) = Setup();
            var id = await AddReview(db, body);

            Assert.Equal(0, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions(), NullLogger.Instance, default));

            var r = await db.DirectoryEntryReviews.SingleAsync(x => x.DirectoryEntryReviewId == id);
            Assert.Equal(ReviewModerationStatus.Pending, r.ModerationStatus);
            Assert.Null(r.AutoApprovedUtc);
            Assert.False(r.AiOrderAutoApprove); // not tried again on every pass
            Assert.Contains("Not approved automatically", r.AiOrderCheckDetails);
            Assert.Empty(publish.Reviews);
        }

        [Fact]
        public async Task NotMarked_OrSwitchedOff_OrOverTheDailyLimit_StaysPending()
        {
            var (sp, db, _) = Setup();
            var unmarked = await AddReview(db, CleanBody, marked: false);
            Assert.Equal(0, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions(), NullLogger.Instance, default));

            var off = await AddReview(db, CleanBody);
            Assert.Equal(0, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions { Enabled = false }, NullLogger.Instance, default));

            var capped = await AddReview(db, CleanBody);
            Assert.Equal(0, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions { DailyCap = 0 }, NullLogger.Instance, default));

            var ids = new[] { unmarked, off, capped };
            Assert.All(await db.DirectoryEntryReviews.Where(x => ids.Contains(x.DirectoryEntryReviewId)).ToListAsync(), x => Assert.Equal(ReviewModerationStatus.Pending, x.ModerationStatus));
        }

        [Fact]
        public async Task ReviewAPersonAlreadyRejected_IsNotTouched()
        {
            var (sp, db, _) = Setup();
            var id = await AddReview(db, CleanBody, status: ReviewModerationStatus.Rejected);
            Assert.Equal(0, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions(), NullLogger.Instance, default));
            Assert.Equal(ReviewModerationStatus.Rejected, (await db.DirectoryEntryReviews.SingleAsync(x => x.DirectoryEntryReviewId == id)).ModerationStatus);
        }

        [Fact]
        public async Task BlockedTermInVerificationDetails_StaysPending_ButALinkThereIsFine()
        {
            var (sp, db, _) = Setup();
            var bad = await AddReview(db, CleanBody, context: "carding");
            var fine = await AddReview(db, CleanBody, context: "order https://pegasusswap.com/order/abc to bc1qexampleaddress0000000000000000000000");
            Assert.Equal(1, await ReviewAutoApprover.RunOnceAsync(sp, new ReviewAutoApproveOptions(), NullLogger.Instance, default));
            Assert.Equal(ReviewModerationStatus.Pending, (await db.DirectoryEntryReviews.SingleAsync(x => x.DirectoryEntryReviewId == bad)).ModerationStatus);
            Assert.Equal(ReviewModerationStatus.Approved, (await db.DirectoryEntryReviews.SingleAsync(x => x.DirectoryEntryReviewId == fine)).ModerationStatus);
        }

        private static (IServiceProvider Services, ApplicationDbContext Db, FakePublish Publish) Setup()
        {
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"auto-approve-{Guid.NewGuid()}").Options);
            db.ReviewTags.AddRange(
                new ReviewTag { ReviewTagId = 1, Name = "Valid Order", Slug = "valid-order" },
                new ReviewTag { ReviewTagId = 2, Name = "Under $50", Slug = "under-50", MaxUsd = 50 },
                new ReviewTag { ReviewTagId = 4, Name = "$50-200", Slug = "50-200", MinUsd = 50, MaxUsd = 200 },
                new ReviewTag { ReviewTagId = 15, Name = "Funds held", Slug = "funds-held" });
            db.DirectoryEntries.Add(new DirectoryEntry { DirectoryEntryId = 5, Name = "PegasusSwap", DirectoryEntryKey = "pegasusswap", Link = "https://pegasusswap.com", DirectoryStatus = DirectoryStatus.Verified });
            db.SaveChanges();
            var publish = new FakePublish();
            var sp = new ServiceCollection()
                .AddSingleton(db)
                .AddSingleton<IUserContentModerationService>(new UserContentModerationService(new FixedBlacklist("carding")))
                .AddSingleton<IDirectoryEntryReviewTagRepository>(new DirectoryEntryReviewTagRepository(db))
                .AddSingleton<IReviewTagRepository>(new ReviewTagRepository(db))
                .AddSingleton<IStaticPublishService>(publish)
                .BuildServiceProvider();
            return (sp, db, publish);
        }

        private static async Task<int> AddReview(ApplicationDbContext db, string body, bool marked = true, ReviewModerationStatus status = ReviewModerationStatus.Pending, string? context = null)
        {
            var r = new DirectoryEntryReview
            {
                DirectoryEntryId = 5,
                Rating = 5,
                Body = body,
                OrderUrl = "https://pegasusswap.com/order/" + Guid.NewGuid().ToString("N"),
                OrderProofContext = context,
                ModerationStatus = status,
                AiOrderCheckResult = AiOrderCheckResult.ChecksOut,
                AiOrderAutoApprove = marked,
                AiSuggestedTags = "Valid Order, $50-200, Funds held",
                AuthorFingerprint = "F" + Guid.NewGuid().ToString("N"),
            };
            db.DirectoryEntryReviews.Add(r);
            await db.SaveChangesAsync();
            db.DirectoryEntryReviewTags.Add(new DirectoryEntryReviewTag { DirectoryEntryReviewId = r.DirectoryEntryReviewId, ReviewTagId = 2 });
            await db.SaveChangesAsync();
            return r.DirectoryEntryReviewId;
        }

        private sealed class FixedBlacklist : ISearchBlacklistCache
        {
            private readonly HashSet<string> terms;

            public FixedBlacklist(params string[] terms) => this.terms = new HashSet<string>(terms, StringComparer.OrdinalIgnoreCase);

            public Task<HashSet<string>> GetTermsAsync(CancellationToken ct = default) => Task.FromResult(this.terms);

            public void Invalidate()
            {
            }
        }

        private sealed class FakePublish : IStaticPublishService
        {
            public List<int> Reviews { get; } = new ();

            public DirectoryManager.Web.Models.StaticPublishing.StaticPublishMode Mode => default;

            public Task<IReadOnlyList<string>> PathsForEntryAsync(int directoryEntryId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            public Task EnqueueForEntryAsync(int directoryEntryId, string reason, IEnumerable<string>? pathsBefore = null, CancellationToken ct = default) => Task.CompletedTask;

            public Task EnqueueForReviewAsync(int directoryEntryReviewId, string reason, CancellationToken ct = default)
            {
                this.Reviews.Add(directoryEntryReviewId);
                return Task.CompletedTask;
            }

            public Task EnqueueForReplyAsync(int directoryEntryReviewCommentId, string reason, CancellationToken ct = default) => Task.CompletedTask;

            public Task EnqueueAsync(IEnumerable<string> paths, string reason, CancellationToken ct = default) => Task.CompletedTask;

            public Task RequestFullCrawlAsync(string reason, CancellationToken ct = default, bool runNow = false) => Task.CompletedTask;
        }
    }
}
