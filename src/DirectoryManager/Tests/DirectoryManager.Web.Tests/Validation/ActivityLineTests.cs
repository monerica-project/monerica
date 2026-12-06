using DirectoryManager.Web.Helpers;
using Xunit;

namespace DirectoryManager.Web.Tests.Validation
{
    public class ActivityLineTests
    {
        [Fact]
        public void AllThreeFactsWithDailyPace()
        {
            Assert.Equal(
                "Past 30 days: 114 new listings (about 4 a day), 1,531 listings updated and 86 new reviews.",
                ActivityLine.Build(114, 1531, 86));
        }

        [Fact]
        public void SlowPeriodsUseAWeeklyPace()
        {
            Assert.Equal("Past 30 days: 12 new listings (about 3 a week) and 1 listing updated.", ActivityLine.Build(12, 1, 0));
        }

        [Fact]
        public void NothingToReportShowsNothing()
        {
            Assert.Equal(string.Empty, ActivityLine.Build(0, 0, 0));
        }

        [Fact]
        public void ZeroFactsAreLeftOut()
        {
            Assert.Equal("Past 30 days: 5 new reviews.", ActivityLine.Build(0, 0, 5));
        }
    }
}
