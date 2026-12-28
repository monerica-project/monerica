using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Web.Activity;

namespace DirectoryManager.Web.Tests.Activity
{
    public class ProcessingTimeReportBuilderTests
    {
        private static readonly DateTime T0 = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Now = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        private static ProcessingTimeItem Handled(double hours, SiteActivityType type = SiteActivityType.NewListing, DateTime? at = null) =>
            new(type, at ?? T0, (at ?? T0).AddHours(hours));

        [Fact]
        public void Average_median_and_spread_come_from_handled_items_only()
        {
            var items = new List<ProcessingTimeItem>
            {
                Handled(1), Handled(2), Handled(3), Handled(4), Handled(90),
                new(SiteActivityType.NewListing, T0, null),                    // still waiting
                new(SiteActivityType.Review, T0, T0, true),                    // went live with no review
            };

            var s = ProcessingTimeReportBuilder.Stats(items, Now);

            Assert.Equal(7, s.Submitted);
            Assert.Equal(5, s.Handled);
            Assert.Equal(1, s.PublishedWithoutReview);
            Assert.Equal(1, s.Waiting);
            Assert.Equal(TimeSpan.FromHours(20), s.Average);
            Assert.Equal(TimeSpan.FromHours(3), s.Median);
            Assert.Equal(TimeSpan.FromHours(90), s.Percentile90);
            Assert.Equal(TimeSpan.FromHours(90), s.Longest);
            Assert.Equal(80.0, s.WithinDayShare);
            Assert.Equal(Now - T0, s.OldestWaiting);
        }

        [Fact]
        public void Nothing_handled_gives_no_times_instead_of_zero()
        {
            var s = ProcessingTimeReportBuilder.Stats(new[] { new ProcessingTimeItem(SiteActivityType.Review, T0, T0, true) }, Now);

            Assert.Equal(0, s.Handled);
            Assert.Null(s.Average);
            Assert.Null(s.Median);
            Assert.Null(s.WithinDayShare);
            Assert.Null(s.OldestWaiting);
        }

        [Fact]
        public void Every_type_gets_a_row_even_with_nothing_submitted()
        {
            var byType = ProcessingTimeReportBuilder.ByType(new[] { Handled(2, SiteActivityType.ProblemReport) }, Now);

            Assert.Equal(ActivityReportBuilder.Types.Count, byType.Count);
            Assert.Equal(1, byType[SiteActivityType.ProblemReport].Handled);
            Assert.Equal(0, byType[SiteActivityType.Review].Submitted);
        }

        [Fact]
        public void Months_group_by_submit_date_oldest_first()
        {
            var sept = new DateTime(2026, 9, 30, 23, 0, 0, DateTimeKind.Utc);
            var rows = ProcessingTimeReportBuilder.ByMonth(new[] { Handled(5), Handled(48, at: sept) }, Now);

            Assert.Equal(2, rows.Count);
            Assert.Equal(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), rows[0].MonthStart);
            Assert.Equal(TimeSpan.FromHours(48), rows[0].Stats.Median);   // counted in the month it was sent
            Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), rows[1].MonthStart);
        }

        [Theory]
        [InlineData(0.5, 2, 1)]    // two values: the lower one
        [InlineData(0.5, 3, 2)]
        [InlineData(0.9, 10, 9)]
        [InlineData(0.9, 1, 1)]
        public void Percentile_uses_the_nearest_rank(double fraction, int count, int expectedHours)
        {
            var list = Enumerable.Range(1, count).Select(h => TimeSpan.FromHours(h)).ToList();
            Assert.Equal(TimeSpan.FromHours(expectedHours), ProcessingTimeReportBuilder.Percentile(list, fraction));
        }

        [Theory]
        [InlineData(20, "under 1 min")]
        [InlineData(45 * 60, "45 min")]
        [InlineData(3.5 * 3600, "3.5 hours")]
        [InlineData(47 * 3600, "47 hours")]
        [InlineData(4.2 * 86400, "4.2 days")]
        public void Durations_read_in_the_natural_unit(double seconds, string expected) =>
            Assert.Equal(expected, ProcessingTimeReportBuilder.Format(TimeSpan.FromSeconds(seconds)));

        [Fact]
        public void No_duration_shows_a_dash() => Assert.Equal("-", ProcessingTimeReportBuilder.Format(null));
    }
}
