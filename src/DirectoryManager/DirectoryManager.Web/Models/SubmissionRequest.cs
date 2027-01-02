using System.ComponentModel.DataAnnotations;
using DirectoryManager.Data.Enums;
using DirectoryManager.Utilities.Validation;
using DirectoryManager.Web.Attributes;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.ModelBinding;

namespace DirectoryManager.Web.Models
{
    public class SubmissionRequest : IValidatableObject
    {
        private string description = string.Empty;
        private string? note;

        public int? SubmissionId { get; set; }

        /// <summary>The draft's public token. The public form carries this, never the internal number.</summary>
        public Guid? DraftToken { get; set; }

        // URL — validated by UrlHelper in the controller; do NOT Unicode-clean.
        [Required]
        [MaxLength(500)]
        [Display(Name = "Link", Prompt = "https://yoursite.net")]
        public string Link { get; set; } = string.Empty;

        [Required]
        [MaxLength(65)]
        [Display(Name = "Name", Prompt = "Company or project name")]
        [CleanSingleLine]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Max length of the listing description. Kept short by design so listing cards stay
        /// compact; the DB column allows more, but 175 is the intended editorial limit and is
        /// enforced identically on the admin edit form (see DirectoryEntryEditViewModel).
        /// </summary>
        public const int DescriptionMaxLength = DirectoryManager.Data.Helpers.ListingText.DescriptionMaxLength;

        // No [MaxLength] here on purpose: a hard HTML maxlength silently truncates a pasted
        // description (and blocks editing existing longer listings). The length is enforced in
        // the controller with a clear over-length error instead (see SubmissionController), so
        // nothing is cut off silently — same pattern as Note below.
        [Required(ErrorMessage = "Please add a short description of your listing.")]
        [Display(Name = "Description", Prompt = "Describe your listing")]
        [CleanMultiLine]
        public string Description { get => this.description; set => this.description = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value) ?? string.Empty; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Link 2", Prompt = "Link 2")]
        public string? Link2 { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Link 3", Prompt = "Link 3")]
        public string? Link3 { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Proof Link", Prompt = "Where it shows acceptance on site if NOT on main link")]
        public string? ProofLink { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Video Link", Prompt = "Video link of using the site")]
        public string? VideoLink { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Source Code Link", Prompt = "Link to the source code, e.g. GitHub or Codeberg")]
        public string? SourceCodeLink { get; set; }

        [MaxLength(255)]
        [Display(Name = "Email", Prompt = "contact@example.com")]
        [CleanSingleLine]
        [UrlOrEmail(AllowUrl = false)]
        public string? Email { get; set; }

        [MaxLength(255)]
        [Display(Name = "Messenger", Prompt = "Full link, e.g. https://t.me/yourname or https://signal.me/...")]
        [CleanSingleLine]
        [UrlOrEmail]
        public string? Messenger { get; set; }

        [MaxLength(255)]
        [Display(Name = "Social", Prompt = "Full link, e.g. https://x.com/yourname")]
        [CleanSingleLine]
        [UrlOrEmail]
        public string? Social { get; set; }

        // Physical address (optional, only for a real place people can visit or mail).
        // The country is CountryCode; never put the country in these fields.
        [MaxLength(150)]
        [Display(Name = "Street Address", Prompt = "Example: 123 Main St, Suite 4")]
        [CleanSingleLine]
        public string? StreetAddress { get; set; }

        [MaxLength(75)]
        [Display(Name = "City", Prompt = "Example: Miami Beach")]
        [CleanSingleLine]
        public string? City { get; set; }

        [MaxLength(75)]
        [Display(Name = "State/Region", Prompt = "Example: Florida")]
        [CleanSingleLine]
        public string? StateRegion { get; set; }

        [MaxLength(20)]
        [Display(Name = "Postal Code", Prompt = "Example: 33139")]
        [CleanSingleLine]
        public string? PostalCode { get; set; }

        // 2-letter country code — leave raw.
        [Display(Name = "Country")]
        [MaxLength(2)]
        public string? CountryCode { get; set; }

        // ASCII-armored PGP key — validated by PgpKeyValidator; MUST stay raw.
        // [AllowHtml] exempts it from the HTML guard (armored keys can carry angle
        // brackets, e.g. a Comment/UID email); Validate() below still requires it to
        // be a genuine PGP public key so the exemption can't smuggle markup.
        [AllowHtml]
        [StringLength(20000, ErrorMessage = "The PGP key is too long. Paste a single public key block.")]
        [Display(Name = "PGP Key", Prompt = "PGP Key")]
        public string? PgpKey { get; set; }

        [MaxLength(75)]
        [Display(Name = "Processor", Prompt = "Payment processing company/ plugin")]
        [CleanSingleLine]
        public string? Processor { get; set; }

        /// <summary>
        /// Max length of the public note shown on the listing. Kept short by design (editorial
        /// limit, well under the DB column) so notes stay concise; enforced identically on the
        /// admin edit form (see DirectoryEntryEditViewModel).
        /// </summary>
        public const int NoteMaxLength = DirectoryManager.Data.Helpers.ListingText.NoteMaxLength;

        // No [MaxLength] here on purpose: that renders a hard HTML maxlength that silently
        // truncates a pasted note. The length is enforced in the controller with a clear
        // over-length error instead (see SubmissionController), so nothing is cut off silently.
        [Display(Name = "Note", Prompt = "Coupon/discount codes, fees, or special ordering steps shown on your listing — e.g. 'Use code XMR10 for 10% off', 'Pay by email', or 'Minimum order $50'")]
        [CleanMultiLine]
        public string? Note { get => this.note; set => this.note = DirectoryManager.Data.Helpers.ListingText.NormalizeLineBreaks(value); }

        /// <summary>Max length of the private note the submitter sends to the reviewer/admin.</summary>
        public const int NoteToAdminMaxLength = 500;

        [StringLength(NoteToAdminMaxLength, ErrorMessage = "The note to the admin can be at most {1} characters. Please shorten your message.")]
        [Display(Name = "Note To Admin", Prompt = "Notes to admin reviewing submission")]
        [CleanMultiLine]
        public string? NoteToAdmin { get; set; }

        [Display(Name = "SubCategoryId", Prompt = "Select subcategory")]
        public int? SubCategoryId { get; set; }

        [MaxLength(100)]
        [Display(Name = "Additional or Suggested Category", Prompt = "Category > Subcategory")]
        [CleanSingleLine]
        public string? SuggestedSubCategory { get; set; }

        public int? DirectoryEntryId { get; set; }

        [Display(Name = "Suggested Status", Prompt = "Status")]
        public DirectoryStatus? DirectoryStatus { get; set; }

        // The listing's status when the submitter opened the form. Display-only: it labels the
        // default "Keep current status" option and is never written to a listing.
        public DirectoryStatus? CurrentDirectoryStatus { get; set; }

        /// <summary>The label. Only a signed-in admin's value is used; see <see cref="KycPolicyUrl"/>.</summary>
        [Display(Name = "KYC Policy")]
        public KycPolicy? KycPolicy { get; set; }

        /// <summary>Page on the site that states its KYC policy; the directory sets the label from it.</summary>
        [MaxLength(500)]
        [Display(Name = "KYC policy page", Prompt = "https://example.com/terms")]
        public string? KycPolicyUrl { get; set; }

        // Liquidity + deposit guarantees — primarily for instant-swap exchanges; all optional.
        // Liquidity defaults to NotApplicable (most listings). Guarantees is a list (up to 4) of
        // link + amount + currency, bound from indexed form fields (Guarantees[i].Link / .Amount /
        // .Currency) and validated in the controller (a link and an amount are required together).
        [Display(Name = "Liquidity")]
        public Liquidity Liquidity { get; set; } = Liquidity.NotApplicable;

        /// <summary>Fixed and/or float rates (exchanges only; optional).</summary>
        [Display(Name = "Rate type")]
        public RateType RateType { get; set; } = RateType.NotApplicable;

        /// <summary>Whether the website needs JavaScript. Unknown = Not Stated.</summary>
        public SiteJavaScript SiteJavaScript { get; set; } = SiteJavaScript.Unknown;

        /// <summary>Countries not served, as typed: codes or names, comma-separated (normalized on save).</summary>
        [Display(Name = "Countries not served", Prompt = "e.g. US, GB, Iran")]
        [CleanSingleLine]
        public string? RestrictedCountries { get; set; }

        [Display(Name = "VPN")]
        public VpnPolicy VpnPolicy { get; set; } = VpnPolicy.Unknown;

        [Display(Name = "Tor")]
        public TorPolicy TorPolicy { get; set; } = TorPolicy.Unknown;

        [Display(Name = "Other restrictions", Prompt = "e.g. Minimum age 18")]
        [CleanSingleLine]
        public string? OtherRestrictions { get; set; }

        public List<DirectoryManager.Data.Models.GuaranteeItem> Guarantees { get; set; } = new();

        /// <summary>Contact methods, bound from indexed form fields (Contacts[i].Type / .Value / .Label).</summary>
        public List<DirectoryManager.Data.Models.ContactItem> Contacts { get; set; } = new();

        [MaxLength(255)]
        [Display(Name = "Tags", Prompt = "comma-separated, e.g. vpn, privacy")]
        [CleanSingleLine]
        public string? Tags { get; set; }

        public List<int> SelectedTagIds { get; set; } = new();

        [MaxLength(2000)]
        public string? SelectedTagIdsCsv { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Related Link 1", Prompt = "Optional")]
        public string? RelatedLink1 { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Related Link 2", Prompt = "Optional")]
        public string? RelatedLink2 { get; set; }

        // URL
        [MaxLength(500)]
        [Display(Name = "Related Link 3", Prompt = "Optional")]
        public string? RelatedLink3 { get; set; }

        [MaxLength(4)]
        public string? FoundedYear { get; set; }

        [MaxLength(2)]
        public string? FoundedMonth { get; set; }

        [MaxLength(2)]
        public string? FoundedDay { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var results = new List<ValidationResult>(InputHtmlGuard.Validate(this));

            // PgpKey is [AllowHtml]-exempt from the guard, so require it to be a genuine
            // ASCII-armored PGP public key — the exemption must not smuggle real markup.
            // A valid sign-only / certify-only key (e.g. the Qubes master signing key) is ACCEPTED
            // here — it's a legitimate published identity key worth storing and displaying. The
            // encryption-subkey requirement applies only to the owner self-verification flow
            // (SiteOwnerAdminController), which verifies by encrypting a one-time code to the key.

            if (!string.IsNullOrWhiteSpace(this.PgpKey) && !PgpKeyValidator.IsValid(this.PgpKey))
            {
                results.Add(new ValidationResult(
                    "The PGP public key block you entered is not valid. " +
                    "Please supply a valid ASCII-armored PGP public key.",
                    new[] { nameof(this.PgpKey) }));
            }

            // Descriptions must read as clean directory copy: no sentence may end with an
            // exclamation mark. This flags a "!" that terminates a sentence (end of the text, or
            // before whitespace, allowing closing quotes/brackets like great!") while still
            // permitting a "!" that is part of a name mid-word (e.g. "Yahoo!Store").
            if (!string.IsNullOrWhiteSpace(this.Description) &&
                System.Text.RegularExpressions.Regex.IsMatch(this.Description, "!+[\"')\\]”’]*(?=\\s|$)"))
            {
                results.Add(new ValidationResult(
                    "Sentences in the description can't end with an exclamation mark (\"!\"). " +
                    "Please rephrase so no sentence ends with \"!\".",
                    new[] { nameof(this.Description) }));
            }

            // No all-caps copy (2026-11-28: a listing went live as "HIGH-RISK INFRASTRUCTURE ...").
            if (DirectoryManager.Data.Helpers.ListingText.IsShouting(this.Description))
            {
                results.Add(new ValidationResult(
                    "Please write the description in normal sentence case, not in capital letters.",
                    new[] { nameof(this.Description) }));
            }

            if (DirectoryManager.Data.Helpers.ListingText.IsShouting(this.Note))
            {
                results.Add(new ValidationResult(
                    "Please write the note in normal sentence case, not in capital letters.",
                    new[] { nameof(this.Note) }));
            }

            results.AddRange(RestrictionValidation.Validate(this.RestrictedCountries, this.TorPolicy, this.OtherRestrictions, this.Link, this.Link2, this.Link3));

            // The proof link is only useful when it points to a DIFFERENT page than the main link.
            // Submitters keep pasting the same URL for both; reject that so they either provide a
            // real separate proof page or leave it blank.
            if (!string.IsNullOrWhiteSpace(this.ProofLink) && !string.IsNullOrWhiteSpace(this.Link)
                && NormalizeUrlForCompare(this.ProofLink) == NormalizeUrlForCompare(this.Link))
            {
                results.Add(new ValidationResult(
                    "The proof link is the same as the main link. Only add a proof link when it's a " +
                    "different page than the main link — otherwise leave it blank.",
                    new[] { nameof(this.ProofLink) }));
            }

            return results;
        }

        // Loosely normalizes a URL so trivially-different forms of the same page compare equal:
        // lowercased, scheme dropped, a leading "www." dropped, and trailing slashes trimmed.
        // Paths are preserved, so a genuinely different proof page still differs from the main link.
        private static string NormalizeUrlForCompare(string? url)
        {
            var s = (url ?? string.Empty).Trim().ToLowerInvariant();
            if (s.StartsWith("https://"))
            {
                s = s.Substring(8);
            }
            else if (s.StartsWith("http://"))
            {
                s = s.Substring(7);
            }

            if (s.StartsWith("www."))
            {
                s = s.Substring(4);
            }

            return s.TrimEnd('/');
        }

        public List<string> GetRelatedLinksNormalized(int max = 3)
        {
            return new[] { this.RelatedLink1, this.RelatedLink2, this.RelatedLink3 }
                .Select(x => (x ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .ToList();
        }
    }
}
