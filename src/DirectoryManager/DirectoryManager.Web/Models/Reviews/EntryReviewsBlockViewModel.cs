using DirectoryManager.Data.Models.Reviews;

namespace DirectoryManager.Web.Models.Reviews
{
    public class EntryReviewsBlockViewModel
    {
        public int DirectoryEntryId { get; set; }

        // Display name of the listed site — used as the reviewed entity's schema.org name.
        public string DirectoryEntryName { get; set; } = string.Empty;

        // The listing's website; emails at its domain are shown unmasked in reviews and replies.
        public string? ListingLink { get; set; }

        public bool ReviewsDisabled { get; set; }

        // True only when the listing is in Admitted status (i.e. not yet Verified),
        // so a public "Request verification" prompt should be shown.
        public bool ShowRequestVerification { get; set; }

        // Used by _EntryReviews.cshtml
        public int ReviewCount { get; set; }

        /// <summary>Approved reviews tagged "Valid Order" (order checked by hand).</summary>
        public int VerifiedOrderCount { get; set; }

        /// <summary>Verified orders that state an amount band, and their estimated average (USD).</summary>
        public int VerifiedOrderAmountCount { get; set; }

        public decimal? VerifiedOrderAverageUsd { get; set; }

        /// <summary>Exchanges say "swap"; everything else says "order".</summary>
        public bool IsExchange { get; set; }
        public double? AverageRating { get; set; }

        public List<DirectoryEntryReview> Reviews { get; set; } = new();

        // ✅ Pinned official reviews, rendered above the crowd reviews.
        public List<DirectoryEntryReview> OfficialReviews { get; set; } = new();

        // key = DirectoryEntryReviewId
        public Dictionary<int, List<DirectoryEntryReviewComment>> RepliesByReviewId { get; set; }
            = new();

        // ✅ paging
        public int CurrentPage { get; set; } = 1;
        public int TotalPages { get; set; } = 1;
        public int PageSize { get; set; } = 10;

        // ✅ needed to build /site/{key}/page/{n}
        public string DirectoryEntryKey { get; set; } = string.Empty;

        public int Rating5Count { get; set; }
        public int Rating4Count { get; set; }
        public int Rating3Count { get; set; }
        public int Rating2Count { get; set; }
        public int Rating1Count { get; set; }

        public int RatingTotalCount => this.Rating1Count + this.Rating2Count + this.Rating3Count + this.Rating4Count + this.Rating5Count;

        public IReadOnlyDictionary<string, int> AuthorPostCountsByFingerprint { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }
}
