using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.BaseModels;

namespace DirectoryManager.Data.Models
{
    public class DirectoryEntry : UserStateInfo, IEquatable<DirectoryEntry>
    {
        private string? description;
        private string? note;

        [Key] // Primary Key
        public int DirectoryEntryId { get; set; }

        [Required]
        [MaxLength(255)]
        required public string Name { get; set; }

        [MaxLength(255)]
        required public string DirectoryEntryKey { get; set; } = Guid.NewGuid().ToString();

        [Required]
        [Url]
        [MaxLength(500)]
        public string Link { get; set; } = string.Empty;

        /// <summary>
        /// Affiliate link of main link.
        /// </summary>
        [MaxLength(500)]
        public string? LinkA { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Link2 { get; set; }

        /// <summary>
        /// Affiliate link of second link.
        /// </summary>
        [MaxLength(500)]
        public string? Link2A { get; set; }

        [MaxLength(500)]
        public string? Link3 { get; set; }

        /// <summary>
        /// Affiliate link of third link.
        /// </summary>
        [MaxLength(500)]
        public string? Link3A { get; set; }

        /// <summary>
        /// An optional link that shows proof as to why they are in the directory.
        /// </summary>
        [MaxLength(500)]
        public string? ProofLink { get; set; } = string.Empty;

        /// <summary>
        /// An optional link that shows a video for the directory entry.
        /// </summary>
        public string? VideoLink { get; set; } = string.Empty;

        /// <summary>
        /// An optional link to the source code for the site (e.g. GitHub, Codeberg).
        /// </summary>
        [MaxLength(500)]
        public string? SourceCodeLink { get; set; }

        [Required]
        public DirectoryStatus DirectoryStatus { get; set; }

        public DirectoryBadge DirectoryBadge { get; set; } = DirectoryBadge.Unknown;

        /// <summary>
        /// The listing's KYC stance. Nullable — a null value means "N/A" (not specified).
        /// </summary>
        public KycPolicy? KycPolicy { get; set; }

        /// <summary>
        /// Where the listing's swap liquidity comes from (primarily instant-swap exchanges).
        /// Defaults to <see cref="Enums.Liquidity.Unknown"/>; only Own/Mixed/ThirdParty display publicly.
        /// </summary>
        public Liquidity Liquidity { get; set; }

        /// <summary>Fixed and/or float swap rates (exchanges). Unknown shows nothing publicly.</summary>
        public RateType RateType { get; set; }

        /// <summary>Whether the website needs JavaScript. Unknown = Not Stated.</summary>
        public SiteJavaScript SiteJavaScript { get; set; }

        /// <summary>Whether the main website is served through Cloudflare. Set by the weekly Cloudflare check only.</summary>
        public CloudflareUsage Cloudflare { get; set; }

        /// <summary>When the Cloudflare check last got an answer for this listing.</summary>
        public DateTime? CloudflareCheckedUtc { get; set; }

        /// <summary>Countries the service does not serve: sorted ISO 3166-1 alpha-2 codes, comma-separated ("CU,IR,KP"). Null = none recorded.</summary>
        [MaxLength(DirectoryManager.Data.Helpers.ListingRestrictions.RestrictedCountriesMaxLength)]
        public string? RestrictedCountries { get; set; }

        /// <summary>Whether a VPN may be used. Unknown = Not Stated.</summary>
        public VpnPolicy VpnPolicy { get; set; }

        /// <summary>Whether Tor may be used. Unknown = Not Stated.</summary>
        public TorPolicy TorPolicy { get; set; }

        /// <summary>Other usage restrictions, short plain text (e.g. "Minimum age 18").</summary>
        [MaxLength(DirectoryManager.Data.Helpers.ListingRestrictions.OtherRestrictionsMaxLength)]
        public string? OtherRestrictions { get; set; }

        /// <summary>
        /// Private notes for admins only. Never shown on any public page, feed, API or in the audit history;
        /// it is read and written only by the admin listing edit page.
        /// </summary>
        [MaxLength(4000)]
        [System.Text.Json.Serialization.JsonIgnore]
        public string? AdminNotes { get; set; }

        /// <summary>
        /// The two-letter ISO country code.
        /// </summary>
        [MaxLength(2)]
        public string? CountryCode { get; set; }

        [MaxLength(DirectoryManager.Data.Helpers.ListingText.DescriptionMaxLength)]
        public string? Description { get => this.description; set => this.description = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value); }

        /// <summary>Street address line(s), only for a real physical location (optional).</summary>
        [MaxLength(255)]
        public string? StreetAddress { get; set; }

        [MaxLength(255)]
        public string? City { get; set; }

        /// <summary>State, province or region (shown as "State/Region"). Not the country: that is CountryCode.</summary>
        [MaxLength(255)]
        public string? StateRegion { get; set; }

        [MaxLength(32)]
        public string? PostalCode { get; set; }

        [MaxLength(255)]
        public string? Processor { get; set; }

        [MaxLength(DirectoryManager.Data.Helpers.ListingText.NoteMaxLength)]
        public string? Note { get => this.note; set => this.note = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value); }

        [MaxLength(255)]
        public string? Email { get; set; }

        [MaxLength(255)]
        public string? Messenger { get; set; }

        [MaxLength(255)]
        public string? Social { get; set; }

        public string? PgpKey { get; set; }

        // Site-owner opt-in (set via the PGP-authenticated /site/{key}/admin page): when true,
        // the listing's Email is notified once when a new review or reply on this listing is
        // approved/goes live. EnabledUtc gates out the backlog (only items created after this).
        public bool ReviewEmailNotificationsEnabled { get; set; }

        public DateTime? ReviewEmailNotificationsEnabledUtc { get; set; }

        public virtual Subcategory? SubCategory { get; set; }

        public int SubCategoryId { get; set; }

        [Column(TypeName = "date")]
        public DateOnly? FoundedDate { get; set; }

        [NotMapped]
        public string? Tags { get; set; }

        public bool ReviewsDisabled { get; set; }

        // Admin-set per listing: when true, a public review must include the "Verification Details"
        // (e.g. a wallet address or order ID the moderator can check), and such reviews are always
        // held for manual moderation.
        public bool RequireReviewVerificationDetails { get; set; }

        public ICollection<DirectoryEntryTag> EntryTags { get; set; }
           = new List<DirectoryEntryTag>();

        /// <summary>Extra subcategories this listing also appears in (admin-managed).</summary>
        public ICollection<DirectoryEntryAdditionalSubcategory> AdditionalSubcategories { get; set; }
           = new List<DirectoryEntryAdditionalSubcategory>();

        /// <summary>
        /// Display only: set on the copy made by <see cref="DirectoryEntryAdditionalSubcategory.ApplyTo"/>
        /// when this listing is being shown in one of its additional subcategories.
        /// </summary>
        [NotMapped]
        public int? ShownViaAdditionalSubcategoryId { get; set; }

        /// <summary>
        /// The listing's additional links (loaded for search only), so a search for a domain or
        /// app name that's only in an additional link still finds the listing.
        /// </summary>
        [NotMapped]
        public List<string> SearchAdditionalLinks { get; set; } = new();

        /// <summary>A display-only copy (same references for collections and navigations).</summary>
        public DirectoryEntry ShallowCopy() => (DirectoryEntry)this.MemberwiseClone();

        public bool Equals(DirectoryEntry? other)
        {
            if (other == null)
            {
                return false;
            }

            return this.DirectoryEntryId == other.DirectoryEntryId &&
                this.Name == other.Name &&
                this.DirectoryEntryKey == other.DirectoryEntryKey &&
                this.Link == other.Link &&
                this.Link2 == other.Link2 &&
                this.Link3 == other.Link3 &&
                this.DirectoryStatus == other.DirectoryStatus &&
                this.KycPolicy == other.KycPolicy &&
                this.Liquidity == other.Liquidity &&
                this.RateType == other.RateType &&
                this.SiteJavaScript == other.SiteJavaScript &&
                this.RestrictedCountries == other.RestrictedCountries &&
                this.VpnPolicy == other.VpnPolicy &&
                this.TorPolicy == other.TorPolicy &&
                this.OtherRestrictions == other.OtherRestrictions &&
                this.Description == other.Description &&
                this.StreetAddress == other.StreetAddress &&
                this.City == other.City &&
                this.StateRegion == other.StateRegion &&
                this.PostalCode == other.PostalCode &&
                this.Processor == other.Processor &&
                this.Note == other.Note &&
                this.Email == other.Email &&
                this.Messenger == other.Messenger &&
                this.Social == other.Social &&
                this.CountryCode == other.CountryCode &&
                this.PgpKey == other.PgpKey &&
                this.SubCategoryId == other.SubCategoryId &&
                this.ProofLink == other.ProofLink &&
                this.VideoLink == other.VideoLink &&
                this.SourceCodeLink == other.SourceCodeLink &&
                this.FoundedDate == other.FoundedDate;
        }

        public override int GetHashCode()
        {
            return this.DirectoryEntryId.GetHashCode();
        }
    }
}
