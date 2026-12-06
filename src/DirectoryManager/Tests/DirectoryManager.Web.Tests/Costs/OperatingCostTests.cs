using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Implementations;
using DirectoryManager.Web.Models.OperatingCosts;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Web.Tests.Costs
{
    // The operating-cost ledger: what is stored comes back for the right period, and the
    // totals shown on the admin page add up.
    public class OperatingCostTests
    {
        private static readonly DateTime Today = new (2026, 12, 4, 0, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task Costs_AreReturnedForTheChosenYearAndCategoryOnly()
        {
            using var db = NewDb();
            var repo = new OperatingCostRepository(db);
            await repo.CreateAsync(Cost(2025, 11, 2, OperatingCostCategory.Hosting, "HostCo", 40m));
            await repo.CreateAsync(Cost(2026, 1, 1, OperatingCostCategory.Hosting, "HostCo", 45m));
            await repo.CreateAsync(Cost(2026, 12, 31, OperatingCostCategory.Advertising, "AdCo", 500m));
            await repo.CreateAsync(Cost(2027, 1, 1, OperatingCostCategory.Hosting, "HostCo", 50m));

            var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var year = await repo.GetAsync(from, from.AddYears(1), null);
            Assert.Equal(new[] { 500m, 45m }, year.Select(c => c.UsdAmount));

            var hosting = await repo.GetAsync(from, from.AddYears(1), OperatingCostCategory.Hosting);
            Assert.Equal(45m, Assert.Single(hosting).UsdAmount);

            Assert.Equal(4, (await repo.GetAsync(null, null, null)).Count);
            Assert.Equal(new[] { 2027, 2026, 2025 }, await repo.GetYearsAsync());
        }

        [Fact]
        public async Task UpdateAndDelete_ChangeTheStoredCost()
        {
            using var db = NewDb();
            var repo = new OperatingCostRepository(db);
            var cost = Cost(2026, 3, 5, OperatingCostCategory.Domains, "Registrar", 12.5m);
            await repo.CreateAsync(cost);

            var changed = Cost(2026, 3, 6, OperatingCostCategory.Domains, "Registrar", 14m);
            changed.OperatingCostId = cost.OperatingCostId;
            Assert.True(await repo.UpdateAsync(changed));
            Assert.Equal(14m, (await repo.GetByIdAsync(cost.OperatingCostId))!.UsdAmount);
            Assert.False(await repo.UpdateAsync(new OperatingCost { OperatingCostId = 9999, Vendor = "x" }));

            await repo.DeleteAsync(cost.OperatingCostId);
            Assert.Null(await repo.GetByIdAsync(cost.OperatingCostId));
        }

        [Fact]
        public void Summary_AddsUpByCategoryMonthAndVendor()
        {
            var costs = new List<OperatingCost>
            {
                Cost(2026, 1, 3, OperatingCostCategory.Hosting, "HostCo", 100m),
                Cost(2026, 2, 3, OperatingCostCategory.Hosting, "hostco ", 100m),
                Cost(2026, 2, 10, OperatingCostCategory.Advertising, "AdCo", 1000m),
            };

            var s = OperatingCostMath.Summarize(costs, 2026, Today);

            Assert.Equal(1200m, s.Total);
            Assert.Equal(3, s.Count);
            Assert.Equal(100m, s.AveragePerMonth); // 1200 over the 12 months of 2026 so far
            Assert.Equal((OperatingCostCategory.Advertising, 1000m, 1), s.ByCategory[0]);
            Assert.Equal((OperatingCostCategory.Hosting, 200m, 2), s.ByCategory[1]);
            Assert.Equal(2, s.ByMonth.Count);
            Assert.Equal(2, s.ByMonth[0].Month);
            Assert.Equal(1100m, s.ByMonth[0].Total);
            Assert.Equal(100m, s.ByMonth[0].ByCategory[OperatingCostCategory.Hosting]);
            Assert.Equal(2, s.ByVendor.Count); // "HostCo" and "hostco " are one vendor
        }

        [Fact]
        public void Summary_AFinishedYearAveragesOverTwelveMonths_AndAllTimeOverItsSpan()
        {
            var costs = new List<OperatingCost>
            {
                Cost(2025, 6, 1, OperatingCostCategory.Hosting, "HostCo", 600m),
                Cost(2025, 7, 1, OperatingCostCategory.Hosting, "HostCo", 600m),
            };

            Assert.Equal(100m, OperatingCostMath.Summarize(costs, 2025, Today).AveragePerMonth);

            // All time: June 2025 through December 2026 is 19 months.
            Assert.Equal(Math.Round(1200m / 19, 2), OperatingCostMath.Summarize(costs, null, Today).AveragePerMonth);
            Assert.Equal(0m, OperatingCostMath.Summarize(new List<OperatingCost>(), 2026, Today).AveragePerMonth);
        }

        [Fact]
        public void RecurringBills_UseTheLatestPaymentOfEach_SpreadOverItsPeriod()
        {
            var costs = new List<OperatingCost>
            {
                Cost(2026, 10, 1, OperatingCostCategory.Hosting, "HostCo", 90m, OperatingCostFrequency.Monthly),
                Cost(2026, 11, 1, OperatingCostCategory.Hosting, "HostCo", 100m, OperatingCostFrequency.Monthly),
                Cost(2026, 2, 1, OperatingCostCategory.Domains, "Registrar", 120m, OperatingCostFrequency.Yearly),
                Cost(2026, 5, 1, OperatingCostCategory.Advertising, "AdCo", 5000m),
            };

            // 100 (latest monthly) + 120 / 12; the one-time advertising payment is not a bill.
            Assert.Equal(110m, OperatingCostMath.Summarize(costs, 2026, Today).RecurringPerMonth);
        }

        [Fact]
        public void Labels_ComeFromTheDisplayNames()
        {
            Assert.Equal("Hosting & servers", OperatingCostMath.Label(OperatingCostCategory.Hosting));
            Assert.Equal("One time", OperatingCostMath.Label(OperatingCostFrequency.OneTime));
        }

        private static ApplicationDbContext NewDb() =>
            new (new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"op-costs-{Guid.NewGuid()}").Options);

        private static OperatingCost Cost(int y, int m, int d, OperatingCostCategory category, string vendor, decimal usd, OperatingCostFrequency frequency = OperatingCostFrequency.OneTime) =>
            new ()
            {
                PaidDate = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc),
                Category = category,
                Vendor = vendor,
                UsdAmount = usd,
                Frequency = frequency,
                CreatedByUserId = "test",
            };
    }
}
