using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.ProblemReports;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.VerificationRequests;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Tests.RepositoriesTests.ImplementationsTests
{
    // Admin processing-time report source: submit time and the moment an admin acted.
    public class ProcessingTimeRepositoryTests
    {
        private static readonly DateTime From = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime To = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime In = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task Decided_rows_are_handled_at_their_last_update_and_waiting_rows_have_no_time()
        {
            using var context = Seeded();
            var items = await new ProcessingTimeRepository(context).GetProcessingTimesAsync(From, To);

            var newListings = items.Where(i => i.Type == SiteActivityType.NewListing).ToList();
            Assert.Equal(2, newListings.Count);
            Assert.Contains(newListings, i => i.HandledUtc == null);                 // pending
            Assert.Contains(newListings, i => i.HandledUtc == In.AddHours(6));       // approved 6 h later

            var edit = Assert.Single(items, i => i.Type == SiteActivityType.ListingEdit);
            Assert.Equal(In.AddDays(2), edit.HandledUtc);                            // rejected 2 days later

            Assert.Equal(In.AddHours(1), Assert.Single(items, i => i.Type == SiteActivityType.ProblemReport).HandledUtc);
            Assert.Null(Assert.Single(items, i => i.Type == SiteActivityType.VerificationRequest).HandledUtc);
        }

        [Fact]
        public async Task Reviews_and_replies_approved_with_no_later_change_went_live_without_review()
        {
            using var context = Seeded();
            var items = await new ProcessingTimeRepository(context).GetProcessingTimesAsync(From, To);

            var reviews = items.Where(i => i.Type == SiteActivityType.Review).ToList();
            Assert.Equal(3, reviews.Count);
            Assert.Single(reviews, i => i.PublishedWithoutReview);
            Assert.Single(reviews, i => i.HandledUtc == In.AddHours(3) && !i.PublishedWithoutReview);
            Assert.Single(reviews, i => i.HandledUtc == null);                       // flagged: still waiting

            Assert.True(Assert.Single(items, i => i.Type == SiteActivityType.ReviewReply).PublishedWithoutReview);
        }

        [Fact]
        public async Task Drafts_checker_submissions_and_out_of_range_rows_are_left_out()
        {
            using var context = Seeded();
            var items = await new ProcessingTimeRepository(context).GetProcessingTimesAsync(From, To);

            Assert.Equal(3, items.Count(i => i.Type is SiteActivityType.NewListing or SiteActivityType.ListingEdit));
            Assert.Empty(await new ProcessingTimeRepository(context).GetProcessingTimesAsync(From, In));
        }

        [Fact]
        public async Task A_draft_counts_from_when_it_was_sent_not_when_it_was_started()
        {
            using var context = Seeded();
            context.Submissions.Add(new Submission { SubmissionId = 20, CreateDate = From.AddDays(-3), SubmittedUtc = In, UpdateDate = In.AddHours(2), SubmissionStatus = SubmissionStatus.Approved });
            context.SaveChanges();

            var items = await new ProcessingTimeRepository(context).GetProcessingTimesAsync(From, To);
            var sent = Assert.Single(items, i => i.SubmittedUtc == In && i.HandledUtc == In.AddHours(2));
            Assert.Equal(SiteActivityType.NewListing, sent.Type);
        }

        [Fact]
        public void An_update_stamped_before_the_submit_time_never_gives_a_negative_wait()
        {
            var item = ProcessingTimeRepository.Item(SiteActivityType.ProblemReport, In, In.AddMinutes(-5), waiting: false, canPublishUnreviewed: false);

            Assert.Equal(In, item.HandledUtc);
            Assert.False(item.PublishedWithoutReview);
        }

        private static ApplicationDbContext Seeded()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: $"processing-{Guid.NewGuid():N}")
                .Options;

            using (var seed = new ApplicationDbContext(options))
            {
                seed.DirectoryEntries.Add(new DirectoryEntry { DirectoryEntryId = 7, DirectoryEntryKey = "seven", Name = "Seven", Link = "https://seven.example", CreateDate = From.AddDays(-100) });

                seed.Submissions.AddRange(
                    new Submission { SubmissionId = 1, CreateDate = In, SubmissionStatus = SubmissionStatus.Pending },
                    new Submission { SubmissionId = 2, CreateDate = In, UpdateDate = In.AddHours(6), SubmissionStatus = SubmissionStatus.Approved },
                    new Submission { SubmissionId = 3, CreateDate = In, UpdateDate = In.AddDays(2), SubmissionStatus = SubmissionStatus.Rejected, DirectoryEntryId = 7 },

                    // Not counted: a draft, a checker's submission and one outside the range.
                    new Submission { SubmissionId = 4, CreateDate = In, SubmissionStatus = SubmissionStatus.Preview },
                    new Submission { SubmissionId = 5, CreateDate = In, UpdateDate = In.AddHours(1), SubmissionStatus = SubmissionStatus.Approved, DirectoryEntryId = 7, NoteToAdmin = "(automated submission)" },
                    new Submission { SubmissionId = 6, CreateDate = To, SubmissionStatus = SubmissionStatus.Pending });

                seed.DirectoryEntryReviews.AddRange(
                    new DirectoryEntryReview { DirectoryEntryReviewId = 1, DirectoryEntryId = 7, CreateDate = In, ModerationStatus = ReviewModerationStatus.Approved },
                    new DirectoryEntryReview { DirectoryEntryReviewId = 2, DirectoryEntryId = 7, CreateDate = In, UpdateDate = In.AddHours(3), ModerationStatus = ReviewModerationStatus.Rejected },
                    new DirectoryEntryReview { DirectoryEntryReviewId = 3, DirectoryEntryId = 7, CreateDate = In, UpdateDate = In.AddHours(1), ModerationStatus = ReviewModerationStatus.Flagged });
                seed.DirectoryEntryReviewComments.Add(new DirectoryEntryReviewComment { DirectoryEntryReviewCommentId = 1, DirectoryEntryReviewId = 1, CreateDate = In, ModerationStatus = ReviewModerationStatus.Approved });
                seed.ProblemReports.Add(new ProblemReport { ProblemReportId = 1, DirectoryEntryId = 7, CreateDate = In, UpdateDate = In.AddHours(1), Status = ProblemReportStatus.Reviewed });
                seed.VerificationRequests.Add(new VerificationRequest { VerificationRequestId = 1, DirectoryEntryId = 7, CreateDate = In, Status = VerificationRequestStatus.Pending });
                seed.SaveChanges();
            }

            return new ApplicationDbContext(options);
        }
    }
}
