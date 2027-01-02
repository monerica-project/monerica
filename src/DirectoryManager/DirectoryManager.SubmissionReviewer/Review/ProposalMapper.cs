using System.Text.Json;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;

using DirectoryManager.SubmissionReviewer.Text;

namespace DirectoryManager.SubmissionReviewer.Review
{
    /// <summary>Writes a verdict onto the submission's review/Proposed* fields. Never touches the submitted fields.</summary>
    public static class ProposalMapper
    {
        public static SubmissionReviewState StateFor(AiVerdict v) =>
            v.BannedCategory ? SubmissionReviewState.Flagged
            : v.Verdict switch
            {
                "approve_candidate" => SubmissionReviewState.AiApproveCandidate,
                "reject" => SubmissionReviewState.AiRejectCandidate,
                _ => SubmissionReviewState.Flagged,
            };

        /// <param name="subcategoryIdsByName">"Category > Subcategory" (case-insensitive) → id.</param>
        public static void Apply(Submission s, AiVerdict v, IReadOnlyDictionary<string, int> subcategoryIdsByName, IReadOnlyCollection<string>? processorNames = null)
        {
            var p = v.Proposal;
            s.ProposedName = Clean(p.Name, 255) ?? s.Name;

            // Payment processor: only fills an empty field, and only with a name the directory knows
            // (what the submitter typed is kept in the original snapshot either way).
            if (string.IsNullOrWhiteSpace(s.Processor) && processorNames != null && Clean(p.Processor, 255) is string processor)
            {
                var known = processorNames.FirstOrDefault(n => string.Equals(n.Trim(), processor, StringComparison.OrdinalIgnoreCase));
                if (known != null)
                {
                    s.Processor = known.Trim();
                }
            }
            s.ProposedDescription = ListingText.CleanListingText(Clean(p.Description, 175) ?? Clean(s.Description, 175));
            // The note is always the reviewer's final public note: null means "no note", so a
            // promotional or rule-breaking submitted note is never carried over by default.
            s.ProposedNote = ListingText.CleanListingText(Clean(p.Note, 250));
            s.ProposedCountryCode = Clean(p.CountryCode, 2)?.ToUpperInvariant() ?? s.CountryCode;
            s.ProposedStreetAddress = AddressPart(p.StreetAddress, s.StreetAddress, 255);
            s.ProposedCity = AddressPart(p.City, s.City, 255);
            s.ProposedStateRegion = AddressPart(p.StateRegion, s.StateRegion, 255);
            s.ProposedPostalCode = AddressPart(p.PostalCode, s.PostalCode, 32);
            s.ProposedSocial = ContactLink(p.Social, s.Social, s);
            s.ProposedMessenger = ContactLink(p.Messenger, s.Messenger, s);
            s.ProposedTags = Clean(p.Tags, 255) ?? s.Tags;

            // "Not stated" never erases the label a listing already has: that takes evidence.
            var kyc = ParseEnum<KycPolicy>(p.KycPolicy);
            s.ProposedKycPolicy = kyc == null || (kyc == KycPolicy.NotStated && s.DirectoryEntryId != null) ? s.KycPolicy : kyc;
            s.ProposedLiquidity = ParseEnum<Liquidity>(p.Liquidity) ?? (s.Liquidity == Liquidity.Unknown ? null : s.Liquidity);
            s.ProposedRateType = ParseEnum<RateType>(p.RateType) ?? (s.RateType == RateType.Unknown ? null : s.RateType);
            s.ProposedSiteJavaScript = ParseEnum<SiteJavaScript>(p.SiteJavaScript) ?? (s.SiteJavaScript == SiteJavaScript.Unknown ? null : s.SiteJavaScript);

            if (!string.IsNullOrWhiteSpace(v.SuggestedMainSubcategory) &&
                subcategoryIdsByName.TryGetValue(v.SuggestedMainSubcategory.Trim(), out var subId))
            {
                s.ProposedSubCategoryId = subId;
            }
            else
            {
                s.ProposedSubCategoryId = s.SubCategoryId;
                if (!string.IsNullOrWhiteSpace(v.SuggestedMainSubcategory))
                {
                    v.Issues.Add($"Suggested subcategory \"{v.SuggestedMainSubcategory}\" is not in the list; kept the submitted one");
                }
            }

            var others = v.SuggestedSubcategories
                .Select(x => x.Trim())
                .Where(x => x.Length > 0 && subcategoryIdsByName.TryGetValue(x, out var id) && id != s.ProposedSubCategoryId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToList();
            s.ProposedOtherSubcategories = others.Count == 0 ? null : Clean(string.Join("; ", others), 500);

            s.ProposedChangesJson = p.Changes.Count == 0 ? null : JsonSerializer.Serialize(p.Changes);
            s.ReviewVerdict = v.Verdict;
            s.ReviewConfidence = Math.Round((decimal)v.Confidence, 3);
            s.ReviewMoneroEvidence = v.MoneroEvidence;
            s.ReviewSummary = Clean(v.Summary, 1000);
            s.ReviewIssuesJson = v.Issues.Count == 0 ? null : JsonSerializer.Serialize(v.Issues);
            s.ReviewDuplicateOf = Clean(v.DuplicateOf, 500);
            s.ReviewBannedCategory = v.BannedCategory;
            s.ReviewState = StateFor(v);
        }

        private static T? ParseEnum<T>(string? value)
            where T : struct, Enum =>
            !string.IsNullOrWhiteSpace(value) && Enum.TryParse<T>(value.Trim(), true, out var e) && Enum.IsDefined(e) ? e : null;

        // null = keep the submitted value; "" = the reviewer cleared it (e.g. a country typed as a city).
        // Stored as "" when cleared, so "Proposed ?? submitted" readers see the clear.
        private static string? AddressPart(string? proposed, string? submitted, int max) =>
            proposed == null ? Clean(submitted, max) : (Clean(proposed, max) ?? string.Empty);

        // Like AddressPart (null keep / "" clear), and never the same link as another link field:
        // a Social/Messenger that just repeats the website (or proof, etc.) is cleared.
        private static string? ContactLink(string? proposed, string? submitted, Submission s)
        {
            var value = AddressPart(proposed, submitted, 255);
            if (string.IsNullOrEmpty(value) || !value.Contains('.'))
            {
                return value;
            }

            var key = UrlNormalizer.Normalize(value);
            var others = new[] { s.Link, s.Link2, s.Link3, s.ProofLink, s.VideoLink, s.SourceCodeLink };
            return others.Any(o => !string.IsNullOrWhiteSpace(o) && UrlNormalizer.Normalize(o) == key) ? string.Empty : value;
        }

        private static string? Clean(string? s, int max)
        {
            var t = s?.Trim();
            return string.IsNullOrEmpty(t) ? null : t.Length <= max ? t : t[..max];
        }
    }
}
