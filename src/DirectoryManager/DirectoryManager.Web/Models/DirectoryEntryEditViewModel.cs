using System.ComponentModel.DataAnnotations;
using DirectoryManager.Data.Enums;
using DirectoryManager.Utilities.Validation;
using DirectoryManager.Web.Attributes;
using DirectoryManager.Web.Helpers;

namespace DirectoryManager.Web.Models
{
    public class DirectoryEntryEditViewModel : IValidatableObject
    {
        private string description = string.Empty;
        private string? note;

        // Length limits match the public SubmissionRequest so admin edit and public submit
        // validate identically. Both are editorial caps (well under the DB columns) that keep
        // listing cards compact.
        public const int DescriptionMaxLength = DirectoryManager.Data.Helpers.ListingText.DescriptionMaxLength;
        public const int NoteMaxLength = DirectoryManager.Data.Helpers.ListingText.NoteMaxLength;

        public int DirectoryEntryId { get; set; }

        [Required]
        public DirectoryStatus DirectoryStatus { get; set; }

        [Display(Name = "KYC Policy")]
        public KycPolicy? KycPolicy { get; set; }

        [Display(Name = "Liquidity")]
        public Liquidity Liquidity { get; set; } = Liquidity.NotApplicable;

        [Display(Name = "Rate type")]
        public RateType RateType { get; set; } = RateType.NotApplicable;

        /// <summary>Whether the website needs JavaScript. Unknown = Not Stated.</summary>
        public SiteJavaScript SiteJavaScript { get; set; } = SiteJavaScript.Unknown;

        /// <summary>Countries not served, as typed: codes or names, comma-separated (normalized on save).</summary>
        [Display(Name = "Countries not served")]
        public string? RestrictedCountries { get; set; }

        [Display(Name = "VPN")]
        public VpnPolicy VpnPolicy { get; set; } = VpnPolicy.Unknown;

        [Display(Name = "Tor")]
        public TorPolicy TorPolicy { get; set; } = TorPolicy.Unknown;

        [Display(Name = "Other restrictions")]
        public string? OtherRestrictions { get; set; }

        /// <summary>Private notes for admins only; never shown publicly.</summary>
        [Display(Name = "Admin notes")]
        [MaxLength(4000)]
        public string? AdminNotes { get; set; }

        public List<DirectoryManager.Data.Models.GuaranteeItem> Guarantees { get; set; } = new();

        /// <summary>Contact methods (Telegram, SimpleX, a support page, ...), one per form row.</summary>
        public List<DirectoryManager.Data.Models.ContactItem> Contacts { get; set; } = new();

        [Required]
        public int SubCategoryId { get; set; }

        [Required]
        [MaxLength(65)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string Link { get; set; } = string.Empty;

        public string? LinkA { get; set; }
        public string? Link2 { get; set; }
        public string? Link2A { get; set; }
        public string? Link3 { get; set; }
        public string? Link3A { get; set; }
        public string? ProofLink { get; set; }
        public string? VideoLink { get; set; }
        public string? SourceCodeLink { get; set; }
        public string? StreetAddress { get; set; }
        public string? City { get; set; }
        public string? StateRegion { get; set; }
        public string? PostalCode { get; set; }
        public string? CountryCode { get; set; }
        public string? Processor { get; set; }
        [UrlOrEmail(AllowUrl = false)]
        public string? Email { get; set; }

        [UrlOrEmail]
        public string? Messenger { get; set; }

        [UrlOrEmail]
        public string? Social { get; set; }
        [Required(ErrorMessage = "A description is required.")]
        public string Description { get => this.description; set => this.description = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value) ?? string.Empty; }

        public string? Note { get => this.note; set => this.note = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value); }

        // ASCII-armored PGP key — exempt from the HTML guard (armored keys can carry
        // angle brackets, e.g. a Comment/UID email); validated below by PgpKeyValidator.
        [AllowHtml]
        public string? PgpKey { get; set; }

        public string? FoundedYear { get; set; }
        public string? FoundedMonth { get; set; }
        public string? FoundedDay { get; set; }

        public bool ReviewsDisabled { get; set; }

        public bool RequireReviewVerificationDetails { get; set; }

        // Read-only (owner controls these via the PGP /site/{key}/admin page) — shown so the
        // operator can see whether the listing opted into review/reply email notifications.
        public bool ReviewEmailNotificationsEnabled { get; set; }

        public DateTime? ReviewEmailNotificationsEnabledUtc { get; set; }

        // ✅ Existing tags chosen via checkboxes (these are what get persisted)
        public List<int> SelectedTagIds { get; set; } = new();

        // ✅ Optional: allow creating new tags by typing (also persisted if you want)
        // If you want “create/edit ONLY with checkboxes”, just remove this field & UI.
        [MaxLength(200)]
        public string? NewTagsCsv { get; set; }
        public string DirectoryEntryKey { get; set; } = string.Empty;
        public List<string> AdditionalLinks { get; set; } = new();

        // Extra subcategories this listing also appears in (admin-only). Blank fields fall back
        // to the main listing's values.
        public List<AdditionalSubcategoryInput> AdditionalSubcategories { get; set; } = new();

        // Total number of reviews (any moderation status) for this entry.
        public int ReviewCount { get; set; }

        // Rejects HTML/CSS/JS on every string field (incl. Note) unless the
        // property is decorated with [AllowHtml]. Mirrors SubmissionRequest so
        // the admin edit form enforces the same plain-text rule as public submissions.
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var results = new List<ValidationResult>(InputHtmlGuard.Validate(this));

            // Every link field must be a real web address (http or https with a domain),
            // the same rule the public submit form applies.
            foreach (var (member, label, value) in this.LinkFields())
            {
                if (!string.IsNullOrWhiteSpace(value) && !IsWebAddress(value))
                {
                    results.Add(new ValidationResult(
                        $"{label} is not a valid link. Enter a full address that starts with http:// or https://.",
                        new[] { member }));
                }
            }

            // Description / Note length: no hard HTML maxlength on these fields (so a long value
            // is never silently truncated) — surface a clear over-length error instead, at the
            // same limits the public submit enforces. Keeps admin edit and submit in lockstep.
            if (!string.IsNullOrEmpty(this.Description) && this.Description.Length > DescriptionMaxLength)
            {
                results.Add(new ValidationResult(
                    $"The description is {this.Description.Length} characters, which is over the {DescriptionMaxLength}-character limit. Please shorten it.",
                    new[] { nameof(this.Description) }));
            }

            if (!string.IsNullOrEmpty(this.Note) && this.Note.Length > NoteMaxLength)
            {
                results.Add(new ValidationResult(
                    $"The note is {this.Note.Length} characters, which is over the {NoteMaxLength}-character limit. Please shorten it.",
                    new[] { nameof(this.Note) }));
            }

            results.AddRange(RestrictionValidation.Validate(this.RestrictedCountries, this.TorPolicy, this.OtherRestrictions, this.Link, this.Link2, this.Link3));

            // PgpKey is [AllowHtml]-exempt from the guard, so require it to be a genuine
            // ASCII-armored PGP public key — the exemption must not smuggle real markup.
            if (!string.IsNullOrWhiteSpace(this.PgpKey))
            {
                if (!PgpKeyValidator.IsValid(this.PgpKey))
                {
                    results.Add(new ValidationResult(
                        "The PGP public key block you entered is not valid. " +
                        "Please supply a valid ASCII-armored PGP public key.",
                        new[] { nameof(this.PgpKey) }));
                }

                // A valid sign-only / certify-only key (e.g. the Qubes master signing key) is allowed
                // — it's a legitimate identity key worth storing. The encryption-subkey requirement
                // applies only to the owner self-verification flow (SiteOwnerAdminController).
            }

            return results;
        }

        private static bool IsWebAddress(string value)
        {
            var v = value.Trim();
            return !v.Any(char.IsWhiteSpace)
                && UrlHelper.IsValidUrl(v)
                && Uri.TryCreate(v, UriKind.Absolute, out var uri)
                && uri.Host.Contains('.')
                && !uri.Host.StartsWith('.')
                && !uri.Host.EndsWith('.');
        }

        private IEnumerable<(string Member, string Label, string? Value)> LinkFields()
        {
            yield return (nameof(this.Link), "Link", this.Link);
            yield return (nameof(this.LinkA), "Link affiliate", this.LinkA);
            yield return (nameof(this.Link2), "Link 2", this.Link2);
            yield return (nameof(this.Link2A), "Link 2 affiliate", this.Link2A);
            yield return (nameof(this.Link3), "Link 3", this.Link3);
            yield return (nameof(this.Link3A), "Link 3 affiliate", this.Link3A);
            yield return (nameof(this.ProofLink), "The proof link", this.ProofLink);
            yield return (nameof(this.VideoLink), "The video link", this.VideoLink);
            yield return (nameof(this.SourceCodeLink), "The source code link", this.SourceCodeLink);
        }
    }
}