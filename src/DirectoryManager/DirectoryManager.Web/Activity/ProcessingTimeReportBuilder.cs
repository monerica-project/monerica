using System.Globalization;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.TransferModels;

namespace DirectoryManager.Web.Activity
{
    /// <summary>
    /// Works out how long submissions waited between being sent and an admin acting on them, for the
    /// admin processing-time report. Items that went live with no moderation step are counted apart
    /// and left out of the averages, so they cannot make the queue look faster than it is.
    /// </summary>
    public static class ProcessingTimeReportBuilder
    {
        public static ProcessingTimeStats Stats(IEnumerable<ProcessingTimeItem> items, DateTime nowUtc)
        {
            var list = items.ToList();
            var waits = list
                .Where(i => i.HandledUtc.HasValue && !i.PublishedWithoutReview)
                .Select(i => i.HandledUtc!.Value - i.SubmittedUtc)
                .OrderBy(w => w)
                .ToList();
            var waiting = list.Where(i => !i.HandledUtc.HasValue).ToList();

            return new ProcessingTimeStats(
                Submitted: list.Count,
                Handled: waits.Count,
                PublishedWithoutReview: list.Count(i => i.PublishedWithoutReview),
                Waiting: waiting.Count,
                Average: waits.Count == 0 ? null : TimeSpan.FromTicks((long)waits.Average(w => (double)w.Ticks)),
                Median: Percentile(waits, 0.5),
                Percentile90: Percentile(waits, 0.9),
                Longest: waits.Count == 0 ? null : waits[^1],
                WithinDayShare: waits.Count == 0 ? null : 100.0 * waits.Count(w => w <= TimeSpan.FromHours(24)) / waits.Count,
                OldestWaiting: waiting.Count == 0 ? null : nowUtc - waiting.Min(i => i.SubmittedUtc));
        }

        public static Dictionary<SiteActivityType, ProcessingTimeStats> ByType(IReadOnlyCollection<ProcessingTimeItem> items, DateTime nowUtc) =>
            ActivityReportBuilder.Types.ToDictionary(t => t, t => Stats(items.Where(i => i.Type == t), nowUtc));

        /// <summary>One row per calendar month (UTC) of the submit date, oldest first; months with nothing are skipped.</summary>
        /// <returns>The month start and its figures.</returns>
        public static List<(DateTime MonthStart, ProcessingTimeStats Stats)> ByMonth(IReadOnlyCollection<ProcessingTimeItem> items, DateTime nowUtc) =>
            items
                .GroupBy(i => new DateTime(i.SubmittedUtc.Year, i.SubmittedUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc))
                .OrderBy(g => g.Key)
                .Select(g => (g.Key, Stats(g, nowUtc)))
                .ToList();

        /// <summary>Nearest-rank percentile of an ascending list (0.5 = median: the middle value, or the lower of the two middle ones).</summary>
        /// <returns>The value at that rank, or null for an empty list.</returns>
        public static TimeSpan? Percentile(IReadOnlyList<TimeSpan> ascending, double fraction)
        {
            if (ascending.Count == 0)
            {
                return null;
            }

            var rank = (int)Math.Ceiling(fraction * ascending.Count);
            return ascending[Math.Clamp(rank, 1, ascending.Count) - 1];
        }

        /// <summary>Short human duration: minutes under an hour, hours under two days, then days.</summary>
        /// <returns>For example "under 1 min", "45 min", "3.5 hours" or "4.2 days"; a dash for no value.</returns>
        public static string Format(TimeSpan? span)
        {
            if (span == null)
            {
                return "-";
            }

            var s = span.Value;
            if (s < TimeSpan.FromMinutes(1))
            {
                return "under 1 min";
            }

            if (s < TimeSpan.FromHours(1))
            {
                return ((int)s.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";
            }

            return s < TimeSpan.FromHours(48)
                ? s.TotalHours.ToString("0.#", CultureInfo.InvariantCulture) + " hours"
                : s.TotalDays.ToString("0.#", CultureInfo.InvariantCulture) + " days";
        }
    }
}
