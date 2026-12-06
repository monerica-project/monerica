using System.ComponentModel.DataAnnotations;
using System.Reflection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Models.OperatingCosts
{
    public static class OperatingCostMath
    {
        /// <summary>
        /// Adds up a set of costs. <paramref name="year"/> is the year being shown (null = all time)
        /// and <paramref name="todayUtc"/> the current day; both only affect the monthly average.
        /// </summary>
        public static OperatingCostSummary Summarize(IReadOnlyCollection<OperatingCost> costs, int? year, DateTime todayUtc)
        {
            var summary = new OperatingCostSummary
            {
                Total = costs.Sum(c => c.UsdAmount),
                Count = costs.Count,
            };

            summary.ByCategory = costs
                .GroupBy(c => c.Category)
                .Select(g => (g.Key, g.Sum(c => c.UsdAmount), g.Count()))
                .OrderByDescending(x => x.Item2)
                .ToList();

            summary.ByMonth = costs
                .GroupBy(c => new { c.PaidDate.Year, c.PaidDate.Month })
                .OrderByDescending(g => g.Key.Year).ThenByDescending(g => g.Key.Month)
                .Select(g => new OperatingCostMonth
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Total = g.Sum(c => c.UsdAmount),
                    ByCategory = g.GroupBy(c => c.Category).ToDictionary(x => x.Key, x => x.Sum(c => c.UsdAmount)),
                })
                .ToList();

            summary.ByVendor = costs
                .GroupBy(c => c.Vendor.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.First().Vendor.Trim(), g.Sum(c => c.UsdAmount), g.Count()))
                .OrderByDescending(x => x.Item2)
                .ToList();

            summary.AveragePerMonth = costs.Count == 0 ? 0m : Math.Round(summary.Total / MonthsCovered(costs, year, todayUtc), 2);

            // The running monthly bill: for each recurring thing (same vendor, category and
            // frequency) take its latest payment and spread it over the months it pays for.
            summary.RecurringPerMonth = Math.Round(
                costs.Where(c => c.Frequency != OperatingCostFrequency.OneTime)
                     .GroupBy(c => new { Vendor = c.Vendor.Trim().ToUpperInvariant(), c.Category, c.Frequency, Description = (c.Description ?? string.Empty).Trim().ToUpperInvariant() })
                     .Select(g => g.OrderByDescending(c => c.PaidDate).First())
                     .Sum(c => c.UsdAmount / MonthsPerPayment(c.Frequency)),
                2);

            return summary;
        }

        public static int MonthsPerPayment(OperatingCostFrequency frequency) => frequency switch
        {
            OperatingCostFrequency.Quarterly => 3,
            OperatingCostFrequency.Yearly => 12,
            _ => 1,
        };

        public static string Label<TEnum>(TEnum value)
            where TEnum : struct, Enum
        {
            var member = typeof(TEnum).GetMember(value.ToString()).FirstOrDefault();
            return member?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? value.ToString();
        }

        private static int MonthsCovered(IReadOnlyCollection<OperatingCost> costs, int? year, DateTime todayUtc)
        {
            if (year.HasValue)
            {
                // A finished year counts 12 months; the current year counts the months so far.
                return year.Value < todayUtc.Year ? 12 : Math.Max(1, todayUtc.Month);
            }

            var first = costs.Min(c => c.PaidDate);
            var last = costs.Max(c => c.PaidDate) > todayUtc ? costs.Max(c => c.PaidDate) : todayUtc;
            return Math.Max(1, ((last.Year - first.Year) * 12) + last.Month - first.Month + 1);
        }
    }
}
