using System.ComponentModel.DataAnnotations;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.DisplayFormatting.Enums;

namespace DirectoryManager.DisplayFormatting.Models
{
    public class DirectoryEntryViewModel
    {
        public int DirectoryEntryId { get; set; }

        [MaxLength(255)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(255)]
        public string DirectoryEntryKey { get; set; } = string.Empty;

        [Url]
        [MaxLength(500)]
        public string Link { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? LinkA { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Link2 { get; set; }

        [MaxLength(500)]
        public string? Link2A { get; set; }

        [MaxLength(500)]
        public string? Link3 { get; set; }

        [MaxLength(500)]
        public string? Link3A { get; set; }

        public DirectoryStatus DirectoryStatus { get; set; } = DirectoryStatus.Unknown;

        public KycPolicy? KycPolicy { get; set; }

        public Liquidity Liquidity { get; set; }

        public RateType RateType { get; set; }

        /// <summary>Whether the website needs JavaScript. Unknown = Not Stated.</summary>
        public SiteJavaScript SiteJavaScript { get; set; }

        public CloudflareUsage Cloudflare { get; set; }

        public DateTime? CloudflareCheckedUtc { get; set; }

        /// <summary>Countries not served (stored ISO code list, e.g. "CU,IR").</summary>
        public string? RestrictedCountries { get; set; }

        public VpnPolicy VpnPolicy { get; set; }

        public TorPolicy TorPolicy { get; set; }

        public string? OtherRestrictions { get; set; }

        /// <summary>The restrictions blurb for the listing page (empty when nothing is recorded).</summary>
        public DirectoryManager.Data.Helpers.RestrictionsSummary Restrictions =>
            DirectoryManager.Data.Helpers.ListingRestrictions.Summarize(
                this.RestrictedCountries,
                this.VpnPolicy,
                this.TorPolicy,
                this.OtherRestrictions,
                DirectoryManager.Data.Helpers.ListingRestrictions.HasOnionLink(this.Link, this.Link2, this.Link3));

        public List<DirectoryManager.Data.Models.GuaranteeItem> Guarantees { get; set; } = new ();

        /// <summary>The listing's contact methods, in display order.</summary>
        public List<DirectoryManager.Data.Models.ContactItem> Contacts { get; set; } = new ();

        public DirectoryBadge DirectoryBadge { get; set; } = DirectoryBadge.Unknown;

        [MaxLength(500)]
        public string? Description { get; set; }

        [MaxLength(255)]
        public string? StreetAddress { get; set; }

        [MaxLength(255)]
        public string? City { get; set; }

        [MaxLength(255)]
        public string? StateRegion { get; set; }

        [MaxLength(32)]
        public string? PostalCode { get; set; }

        [MaxLength(255)]
        public string? Processor { get; set; }

        [MaxLength(1000)]
        public string? Note { get; set; }

        [MaxLength(255)]
        public string? Email { get; set; }

        [MaxLength(255)]
        public string? Messenger { get; set; }

        [MaxLength(255)]
        public string? Social { get; set; }

        public virtual Subcategory? SubCategory { get; set; }

        public int? SubCategoryId { get; set; }

        public DateDisplayOption DateOption { get; set; } = DateDisplayOption.NotDisplayed;

        public bool IsSponsored { get; set; } = false;

        /// <summary>
        /// When the entry first became a sponsor (oldest paid sponsorship's campaign
        /// start, UTC). Null when not a sponsor. Rendered as "Sponsor since {date}".
        /// </summary>
        public DateTime? SponsorSinceUtc { get; set; }

        public bool IsSubCategorySponsor { get; set; } = false;

        /// <summary>Render the compact sponsor header (Name | Tor | I2P + flag) used by the sponsor boxes.</summary>
        public bool SponsorInlineHeader { get; set; }

        /// <summary>
        /// Admin-picked "Featured" listing shown in an unsold category/subcategory sponsor spot.
        /// Renders like a sponsor box (stars, description, See profile) but is NOT paid, so it keeps
        /// its affiliate link (rel="sponsored" only when that link is an affiliate one).
        /// </summary>
        public bool IsFeatured { get; set; }

        /// <summary>
        /// Set by the category/subcategory page when this line is THAT list's featured pick; the line
        /// then shows a small "Featured" chip (only in the regular list, never on the featured box).
        /// </summary>
        public bool IsFeaturedInThisList { get; set; }

        /// <summary>Leave out the extra links block under the name.</summary>
        public bool SkipLinksBlock { get; set; }

        /// <summary>Add a quiet "See profile" link under the description (sponsor boxes).</summary>
        public bool ShowProfileLink { get; set; }

        public bool DisplayAsSponsoredItem { get; set; } = false;

        public string Link2Name { get; set; } = "Link 2";

        public string Link3Name { get; set; } = "Link 3";

        public DateTime? UpdateDate { get; set; }

        public DateTime CreateDate { get; set; }

        public DateOnly? FoundedDate { get; set; }

        public LinkType LinkType { get; set; } = LinkType.Direct;

        public ItemDisplayType ItemDisplayType { get; set; } = ItemDisplayType.Normal;

        public string ItemPath { get; set; } = string.Empty;

        public List<string>? Tags { get; set; }
        public Dictionary<string, string>? TagsAndKeys { get; set; }

        public string? CountryCode { get; set; }

        public string? PgpKey { get; set; }

        [MaxLength(500)]
        public string? ProofLink { get; set; }

        [MaxLength(500)]
        public string? VideoLink { get; set; }

        [MaxLength(500)]
        public string? SourceCodeLink { get; set; }

        public string? FormattedLocation { get; set; }

        /// <summary>
        /// Average rating (Approved reviews only). Null if no ratings.
        /// </summary>
        public double? AverageRating { get; set; }

        /// <summary>
        /// Count of Approved reviews that have a rating value.
        /// </summary>
        public int? ReviewCount { get; set; }

        /// <summary>Approved reviews tagged "Valid Order" (order checked by hand). 0 = none.</summary>
        public int VerifiedOrderCount { get; set; }

        public List<string> AdditionalLinks { get; set; } = new ();
    }
}