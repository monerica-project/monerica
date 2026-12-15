using DirectoryManager.Web.Revenue;

namespace DirectoryManager.Web.Models.Reports
{
    /// <summary>The admin "payments vs. price" page: a date window and the figures for it.</summary>
    public class PriceTimingViewModel
    {
        public DateTime StartDate { get; set; }

        public DateTime EndDate { get; set; }

        public PriceTimingResult Data { get; set; } = new();

        /// <summary>False when the daily price history could not be fetched.</summary>
        public bool PriceHistoryLoaded { get; set; }
    }
}
