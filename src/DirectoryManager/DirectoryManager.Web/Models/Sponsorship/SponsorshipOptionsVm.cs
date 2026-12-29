using DirectoryManager.Web.Controllers;

namespace DirectoryManager.Web.Models.Sponsorship
{
    public class SponsorshipOptionsVm
    {
        public int DirectoryEntryId { get; set; }
        public string ListingName { get; set; } = "";
        public string ListingUrl { get; set; } = "";
        public string DirectoryEntryKey { get; set; } = "";
        public string DirectoryStatus { get; set; } = "";

        public int CategoryId { get; set; }
        public int SubCategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        public string SubcategoryName { get; set; } = "";

        public bool CanAdvertise { get; set; }

        // Meets the video sponsorship rules (Verified + minimum days, strict).
        public bool CanSponsorVideo { get; set; }

        // Why not, when CanSponsorVideo is false (shown beside the disabled button).
        public List<string> VideoIneligibilityReasons { get; set; } = new();
        public List<string> IneligibilityReasons { get; set; } = new();
        public bool ShowSubscribedBanner { get; set; }

        public SponsorshipTypeOptionVm Main { get; set; } = new();
        public SponsorshipTypeOptionVm Category { get; set; } = new();
        public SponsorshipTypeOptionVm Subcategory { get; set; } = new();

        // Subcategory-sponsor options for the listing's ADDITIONAL subcategories.
        public List<AdditionalSubcategoryOptionVm> AdditionalSubcategories { get; set; } = new();

        // Sponsorship is off for the main subcategory: only the options above may be offered.
        public bool OnlyAdditionalSubcategories { get; set; }

        public WaitlistBoardVm WaitlistBoard { get; set; } = new();
        public RecentPaidVm RecentPaid { get; set; } = new();
    }
}
