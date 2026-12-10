using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Revenue
{
    /// <summary>
    /// What the wallet received, from imported Monero GUI history: every incoming transaction
    /// not marked "not revenue" counts as a donation, in XMR and in USD at that day's price.
    /// Outgoing transactions are withdrawals and never count.
    /// </summary>
    public sealed class WalletRevenueSummary
    {
        public decimal TotalReceivedXmr { get; init; }

        public decimal TotalReceivedUsd { get; init; }

        public int IncomingCount { get; init; }

        /// <summary>Counted donations that have no USD value yet (no price found for their day).</summary>
        public int UnpricedCount { get; init; }

        public decimal ExcludedXmr { get; init; }

        public int ExcludedCount { get; init; }

        public decimal TotalSentXmr { get; init; }

        public DateTime? FirstUtc { get; init; }

        public DateTime? LastUtc { get; init; }

        public List<Period> Years { get; init; } = new();

        public List<Period> Months { get; init; } = new();

        /// <param name="Start">First day of the year or month (UTC).</param>
        public sealed record Period(DateTime Start, decimal ReceivedXmr, decimal ReceivedUsd, int Count, int Unpriced);

        public static WalletRevenueSummary Build(IEnumerable<WalletTransaction> transactions)
        {
            var all = transactions.ToList();
            var incoming = all.Where(t => t.Direction == WalletTxDirection.In).ToList();
            var revenue = incoming.Where(t => !t.ExcludedFromRevenue).ToList();
            var excluded = incoming.Where(t => t.ExcludedFromRevenue).ToList();

            static DateTime MonthOf(DateTime d) => new(d.Year, d.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            static Period Sum(DateTime start, IEnumerable<WalletTransaction> rows)
            {
                var list = rows.ToList();
                return new Period(start, list.Sum(t => t.AmountXmr), list.Sum(t => t.AmountUsd ?? 0m), list.Count, list.Count(t => t.AmountUsd is null));
            }

            var months = new List<Period>();
            if (revenue.Count > 0)
            {
                var byMonth = revenue.GroupBy(t => MonthOf(t.OccurredUtc)).ToDictionary(g => g.Key, g => g.ToList());
                for (var m = byMonth.Keys.Min(); m <= byMonth.Keys.Max(); m = m.AddMonths(1))
                {
                    months.Add(Sum(m, byMonth.TryGetValue(m, out var rows) ? rows : new List<WalletTransaction>()));
                }
            }

            return new WalletRevenueSummary
            {
                TotalReceivedXmr = revenue.Sum(t => t.AmountXmr),
                TotalReceivedUsd = revenue.Sum(t => t.AmountUsd ?? 0m),
                IncomingCount = revenue.Count,
                UnpricedCount = revenue.Count(t => t.AmountUsd is null),
                ExcludedXmr = excluded.Sum(t => t.AmountXmr),
                ExcludedCount = excluded.Count,
                TotalSentXmr = all.Where(t => t.Direction == WalletTxDirection.Out).Sum(t => t.AmountXmr),
                FirstUtc = revenue.Count > 0 ? revenue.Min(t => t.OccurredUtc) : null,
                LastUtc = revenue.Count > 0 ? revenue.Max(t => t.OccurredUtc) : null,
                Years = revenue.GroupBy(t => t.OccurredUtc.Year)
                    .OrderByDescending(g => g.Key)
                    .Select(g => Sum(new DateTime(g.Key, 1, 1, 0, 0, 0, DateTimeKind.Utc), g))
                    .ToList(),
                Months = months.OrderByDescending(m => m.Start).ToList(),
            };
        }
    }
}
