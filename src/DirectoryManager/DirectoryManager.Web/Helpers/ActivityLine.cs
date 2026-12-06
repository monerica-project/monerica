using System.Globalization;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// The one-line "how much work went in lately" statement on the home page, built only from
    /// counted facts: listings added, listings edited and reviews approved in the period.
    /// </summary>
    public static class ActivityLine
    {
        public const int Days = 30;

        public static string Build(int newListings, int updatedListings, int newReviews, int days = Days)
        {
            if (days <= 0 || (newListings <= 0 && updatedListings <= 0 && newReviews <= 0))
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (newListings > 0)
            {
                parts.Add($"{Number(newListings)} new listing{Plural(newListings)}{Pace(newListings, days)}");
            }

            if (updatedListings > 0)
            {
                parts.Add($"{Number(updatedListings)} listing{Plural(updatedListings)} updated");
            }

            if (newReviews > 0)
            {
                parts.Add($"{Number(newReviews)} new review{Plural(newReviews)}");
            }

            var joined = parts.Count switch
            {
                1 => parts[0],
                2 => $"{parts[0]} and {parts[1]}",
                _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
            };

            return $"Past {days} days: {joined}.";
        }

        // "about 4 a day" once there is at least one a day on average, otherwise per week.
        private static string Pace(int count, int days)
        {
            double perDay = count / (double)days;
            if (perDay >= 1)
            {
                return $" (about {Number((int)Math.Round(perDay, MidpointRounding.AwayFromZero))} a day)";
            }

            int perWeek = (int)Math.Round(perDay * 7, MidpointRounding.AwayFromZero);
            return perWeek >= 1 ? $" (about {Number(perWeek)} a week)" : string.Empty;
        }

        private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

        private static string Plural(int n) => n == 1 ? string.Empty : "s";
    }
}
