using DirectoryManager.Data.Models;
using DirectoryManager.Web.Revenue;

namespace DirectoryManager.Web.Models.Reports
{
    public class WalletRevenueViewModel
    {
        required public WalletRevenueSummary Summary { get; init; }

        /// <summary>Newest imported transactions (both directions), for review and excluding.</summary>
        public List<WalletTransaction> Recent { get; init; } = new();

        public int TotalRows { get; init; }

        public int Page { get; init; } = 1;

        public int PageSize { get; init; }

        public int TotalPages => this.PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(this.TotalRows / (double)this.PageSize));
    }
}
