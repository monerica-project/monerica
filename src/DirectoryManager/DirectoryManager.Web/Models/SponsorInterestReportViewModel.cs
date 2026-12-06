namespace DirectoryManager.Web.Models
{
    public class SponsorInterestReportViewModel
    {
        /// <summary>True = video sponsorship checkout; false = site sponsor placements.</summary>
        public bool IsVideo { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime EndDate { get; set; }

        public int TotalLooks { get; set; }

        public int ListingCount { get; set; }

        public int StartedPaymentListings { get; set; }

        public int PaidListings { get; set; }

        public List<SponsorInterestWeek> Weeks { get; set; } = new ();

        public List<SponsorInterestListingRow> Listings { get; set; } = new ();

        public List<SponsorInterestEvent> Recent { get; set; } = new ();

        /// <summary>Paging of the "By listing" table (1-based).</summary>
        public int ListingPage { get; set; } = 1;

        public int ListingPages { get; set; } = 1;

        /// <summary>Paging of the "Latest activity" table (1-based).</summary>
        public int ActivityPage { get; set; } = 1;

        public int ActivityPages { get; set; } = 1;
    }
}
