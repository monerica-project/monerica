using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using DirectoryManager.Common.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Utilities.Helpers;

namespace DirectoryManager.Web.Helpers
{
    internal static class ModelComparisonHelpers
    {
        /// <summary>Shown (inside a paragraph) when a submission changes nothing on its listing.</summary>
        public const string NoDifferencesText = "No differences found.";

        public static string CompareEntries(
            DirectoryEntry entry,
            Submission submission,
            IReadOnlyList<string>? entryTagNames = null,
            IReadOnlyList<string>? selectedTagNames = null,
            IReadOnlyList<string>? entryRelatedLinks = null,
            IReadOnlyList<DirectoryManager.Data.Models.GuaranteeItem>? entryGuarantees = null,
            IReadOnlyList<DirectoryManager.Data.Models.ContactItem>? entryContacts = null)
        {
            if (entry == null || submission == null)
            {
                return "<p>Either the DirectoryEntry or the Submission is null.</p>";
            }

            static string NormalizeString(string? value)
            {
                return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
            }

            static bool NotEqualTrimmed(string? a, string? b)
            {
                return !string.Equals(NormalizeString(a), NormalizeString(b), StringComparison.OrdinalIgnoreCase);
            }

            static string Enc(string? value)
            {
                return WebUtility.HtmlEncode(value ?? string.Empty);
            }

            static string FormatValue(object? value)
            {
                return value is null ? "null" : Enc(value.ToString());
            }

            static string FormatLink(string? value)
            {
                var url = value?.Trim();
                if (string.IsNullOrWhiteSpace(url))
                {
                    return "null";
                }

                var safe = Enc(url);
                return $"<a href=\"{safe}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{safe}</a>";
            }

            static List<string> NormalizeLinks(IEnumerable<string?>? links, int max = 3)
            {
                return (links ?? Array.Empty<string?>())
                    .Select(x => (x ?? string.Empty).Trim())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(max)
                    .ToList();
            }

            var differences = new List<string>();

            void AddDifference(string label, object? entryValue, object? submissionValue)
            {
                differences.Add(
                    $"<p><strong>{label}:</strong><br>" +
                    $"<em>Entry:</em><br> {FormatValue(entryValue)}<br>" +
                    $"<em>Submission:</em><br> {FormatValue(submissionValue)}</p>");
            }

            void AddLinkDifference(string label, string? entryValue, string? submissionValue)
            {
                differences.Add(
                    $"<p><strong>{label}:</strong><br>" +
                    $"<em>Entry:</em><br> {FormatLink(entryValue)}<br>" +
                    $"<em>Submission:</em><br> {FormatLink(submissionValue)}</p>");
            }

            // -----------------------------
            // Core fields
            // -----------------------------
            if (NotEqualTrimmed(entry.Name, submission.Name))
            {
                AddDifference("Name", entry.Name, submission.Name);
            }

            if (NotEqualTrimmed(entry.Link, submission.Link))
            {
                AddLinkDifference("Link", entry.Link, submission.Link);
            }

            if (NotEqualTrimmed(entry.Link2, submission.Link2))
            {
                AddLinkDifference("Link2", entry.Link2, submission.Link2);
            }

            if (NotEqualTrimmed(entry.Link3, submission.Link3))
            {
                AddLinkDifference("Link3", entry.Link3, submission.Link3);
            }

            if (NotEqualTrimmed(entry.Description, submission.Description))
            {
                AddDifference("Description", entry.Description, submission.Description);
            }

            if (NotEqualTrimmed(entry.StreetAddress, submission.StreetAddress))
            {
                AddDifference("Street Address", entry.StreetAddress, submission.StreetAddress);
            }

            if (NotEqualTrimmed(entry.City, submission.City))
            {
                AddDifference("City", entry.City, submission.City);
            }

            if (NotEqualTrimmed(entry.StateRegion, submission.StateRegion))
            {
                AddDifference("State/Region", entry.StateRegion, submission.StateRegion);
            }

            if (NotEqualTrimmed(entry.PostalCode, submission.PostalCode))
            {
                AddDifference("Postal Code", entry.PostalCode, submission.PostalCode);
            }

            if (NotEqualTrimmed(entry.CountryCode, submission.CountryCode))
            {
                AddDifference("Country", entry.CountryCode, submission.CountryCode);
            }

            if (NotEqualTrimmed(entry.Processor, submission.Processor))
            {
                AddDifference("Processor", entry.Processor, submission.Processor);
            }

            if (NotEqualTrimmed(entry.Note, submission.Note))
            {
                AddDifference("Note", entry.Note, submission.Note);
            }

            if (!SubmissionProtectedFields.SameContactColumn(entry.Email, submission.Email, entryContacts, submission))
            {
                AddDifference("Email", entry.Email, submission.Email);
            }

            if (!SubmissionProtectedFields.SameContactColumn(entry.Messenger, submission.Messenger, entryContacts, submission))
            {
                AddDifference("Messenger", entry.Messenger, submission.Messenger);
            }

            if (!SubmissionProtectedFields.SameContactColumn(entry.Social, submission.Social, entryContacts, submission))
            {
                AddDifference("Social", entry.Social, submission.Social);
            }

            if (NotEqualTrimmed(entry.PgpKey, submission.PgpKey))
            {
                AddDifference("PgpKey", entry.PgpKey, submission.PgpKey);
            }

            if (NotEqualTrimmed(entry.ProofLink, submission.ProofLink))
            {
                AddDifference("ProofLink", entry.ProofLink, submission.ProofLink);
            }

            if (NotEqualTrimmed(entry.SourceCodeLink, submission.SourceCodeLink))
            {
                AddDifference("SourceCodeLink", entry.SourceCodeLink, submission.SourceCodeLink);
            }

            if (entry.Liquidity != submission.Liquidity)
            {
                AddDifference("Liquidity", EnumHelper.GetDescription(entry.Liquidity), EnumHelper.GetDescription(submission.Liquidity));
            }

            if (entry.RateType != submission.RateType)
            {
                AddDifference("Rate type", EnumHelper.GetDescription(entry.RateType), EnumHelper.GetDescription(submission.RateType));
            }

            if (entry.SiteJavaScript != submission.SiteJavaScript)
            {
                AddDifference("JavaScript", EnumHelper.GetDescription(entry.SiteJavaScript), EnumHelper.GetDescription(submission.SiteJavaScript));
            }

            var entryCountries = DirectoryManager.Data.Helpers.ListingRestrictions.NormalizeCountries(entry.RestrictedCountries);
            var submissionCountries = DirectoryManager.Data.Helpers.ListingRestrictions.NormalizeCountries(submission.RestrictedCountries);
            if (!string.Equals(entryCountries, submissionCountries, StringComparison.Ordinal))
            {
                AddDifference(
                    "Countries not served",
                    DirectoryManager.Data.Helpers.ListingRestrictions.ToInputText(entryCountries),
                    DirectoryManager.Data.Helpers.ListingRestrictions.ToInputText(submissionCountries));
            }

            if (entry.VpnPolicy != submission.VpnPolicy)
            {
                AddDifference("VPN", EnumHelper.GetDescription(entry.VpnPolicy), EnumHelper.GetDescription(submission.VpnPolicy));
            }

            if (entry.TorPolicy != submission.TorPolicy)
            {
                AddDifference("Tor", EnumHelper.GetDescription(entry.TorPolicy), EnumHelper.GetDescription(submission.TorPolicy));
            }

            if (NotEqualTrimmed(entry.OtherRestrictions, submission.OtherRestrictions))
            {
                AddDifference("Other restrictions", entry.OtherRestrictions, submission.OtherRestrictions);
            }

            if (NotEqualTrimmed(entry.VideoLink, submission.VideoLink))
            {
                AddDifference("VideoLink", entry.VideoLink, submission.VideoLink);
            }

            // SubCategory display
            if (entry.SubCategoryId != submission.SubCategoryId)
            {
                // Pass the RAW "Category » Subcategory" path; AddDifference HTML-encodes
                // it exactly once. (Previously this pre-encoded the names AND hard-coded
                // "&gt;", so AddDifference double-encoded it into a literal "&gt;"/"&amp;".)
                string entrySubCategory =
                    CategoryFormatter.Format(entry.SubCategory?.Category?.Name, entry.SubCategory?.Name);
                string submissionSubCategory =
                    CategoryFormatter.Format(submission.SubCategory?.Category?.Name, submission.SubCategory?.Name);

                AddDifference("Subcategory", entrySubCategory, submissionSubCategory);
            }

            // Status
            if (entry.DirectoryStatus != submission.DirectoryStatus)
            {
                AddDifference("Directory Status", entry.DirectoryStatus, submission.DirectoryStatus);
            }

            if (entry.KycPolicy != submission.KycPolicy)
            {
                AddDifference(
                    "KYC Policy",
                    entry.KycPolicy.HasValue ? EnumHelper.GetDescription(entry.KycPolicy.Value) : "Not Stated",
                    submission.KycPolicy.HasValue ? EnumHelper.GetDescription(submission.KycPolicy.Value) : "Not Stated");
            }

            if (entry.FoundedDate != submission.FoundedDate)
            {
                AddDifference("Founded Date", entry.FoundedDate, submission.FoundedDate);
            }

            // -----------------------------
            // Tags diff
            // -----------------------------
            var entrySet = new HashSet<string>(
                (entryTagNames ?? Array.Empty<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim()),
                StringComparer.OrdinalIgnoreCase);

            var selectedSet = new HashSet<string>(
                (selectedTagNames ?? Array.Empty<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim()),
                StringComparer.OrdinalIgnoreCase);

            if (!entrySet.SetEquals(selectedSet))
            {
                var added = selectedSet.Except(entrySet, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
                var removed = entrySet.Except(selectedSet, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

                string entryTagsDisplay = entrySet.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join(", ", entrySet.OrderBy(x => x).Select(Enc));

                string selectedTagsDisplay = selectedSet.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join(", ", selectedSet.OrderBy(x => x).Select(Enc));

                string addedDisplay = added.Count == 0 ? "<i>(none)</i>" : string.Join(", ", added.Select(Enc));
                string removedDisplay = removed.Count == 0 ? "<i>(none)</i>" : string.Join(", ", removed.Select(Enc));

                differences.Add(
                    "<p><strong>Tags:</strong><br>" +
                    $"<em>Entry:</em><br> {entryTagsDisplay}<br>" +
                    $"<em>User selected:</em><br> {selectedTagsDisplay}<br>" +
                    $"<em>Added:</em><br> {addedDisplay}<br>" +
                    $"<em>Removed:</em><br> {removedDisplay}</p>");
            }

            // -----------------------------
            // Related/Additional Links diff
            // -----------------------------
            var entryLinks = NormalizeLinks(entryRelatedLinks, max: 3);
            var submissionLinks = NormalizeLinks(submission.RelatedLinks, max: 3);

            var entryLinksSet = entryLinks.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var submissionLinksSet = submissionLinks.ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (!entryLinksSet.SetEquals(submissionLinksSet))
            {
                var added = submissionLinks.Where(x => !entryLinksSet.Contains(x)).ToList();
                var removed = entryLinks.Where(x => !submissionLinksSet.Contains(x)).ToList();

                string entryDisplay = entryLinks.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join("<br>", entryLinks.Select(x =>
                        $"<a href=\"{Enc(x)}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{Enc(x)}</a>"));

                string submissionDisplay = submissionLinks.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join("<br>", submissionLinks.Select(x =>
                        $"<a href=\"{Enc(x)}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{Enc(x)}</a>"));

                string addedDisplay = added.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join("<br>", added.Select(x =>
                        $"<a href=\"{Enc(x)}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{Enc(x)}</a>"));

                string removedDisplay = removed.Count == 0
                    ? "<i>(none)</i>"
                    : string.Join("<br>", removed.Select(x => $"<span>{Enc(x)}</span>"));

                differences.Add(
                    "<p><strong>Related Links:</strong><br>" +
                    $"<em>Entry:</em><br> {entryDisplay}<br>" +
                    $"<em>Submission:</em><br> {submissionDisplay}<br>" +
                    $"<em>Added:</em><br> {addedDisplay}<br>" +
                    $"<em>Removed:</em><br> {removedDisplay}</p>");
            }

            // -----------------------------
            // Deposit Guarantees diff (link + amount + currency)
            // -----------------------------
            static List<DirectoryManager.Data.Models.GuaranteeItem> NormalizeGuarantees(
                IEnumerable<DirectoryManager.Data.Models.GuaranteeItem>? items)
            {
                return (items ?? Enumerable.Empty<DirectoryManager.Data.Models.GuaranteeItem>())
                    .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Link) && g.Amount.GetValueOrDefault() > 0)
                    .ToList();
            }

            // Normalize the amount (strip scale) so 1000.000000000000 (DB, numeric(38,12)) and 1000
            // (from the submission JSON) compare equal — otherwise an unchanged guarantee shows as
            // both removed and added.
            string GuaranteeKey(DirectoryManager.Data.Models.GuaranteeItem g) =>
                $"{(g.Link ?? string.Empty).Trim().ToLowerInvariant()}|{g.Amount.GetValueOrDefault().ToString("0.############", System.Globalization.CultureInfo.InvariantCulture)}|{(int)g.Currency}";

            string FormatGuarantee(DirectoryManager.Data.Models.GuaranteeItem g)
            {
                var amount = DirectoryManager.Data.Helpers.DepositGuaranteeHelper.FormatAmount(g.Amount.GetValueOrDefault(), g.Currency);
                var link = Enc((g.Link ?? string.Empty).Trim());
                return $"{Enc(amount)} &mdash; <a href=\"{link}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{link}</a>";
            }

            var entryGs = NormalizeGuarantees(entryGuarantees);
            var submissionGs = NormalizeGuarantees(submission.Guarantees);

            var entryGKeys = entryGs.Select(GuaranteeKey).ToHashSet(StringComparer.Ordinal);
            var submissionGKeys = submissionGs.Select(GuaranteeKey).ToHashSet(StringComparer.Ordinal);

            if (!entryGKeys.SetEquals(submissionGKeys))
            {
                var added = submissionGs.Where(g => !entryGKeys.Contains(GuaranteeKey(g))).ToList();
                var removed = entryGs.Where(g => !submissionGKeys.Contains(GuaranteeKey(g))).ToList();

                string Join(List<DirectoryManager.Data.Models.GuaranteeItem> list) =>
                    list.Count == 0 ? "<i>(none)</i>" : string.Join("<br>", list.Select(FormatGuarantee));

                differences.Add(
                    "<p><strong>Deposit Guarantees:</strong><br>" +
                    $"<em>Entry:</em><br> {Join(entryGs)}<br>" +
                    $"<em>Submission:</em><br> {Join(submissionGs)}<br>" +
                    $"<em>Added:</em><br> {Join(added)}<br>" +
                    $"<em>Removed:</em><br> {Join(removed)}</p>");
            }

            // Contact methods diff (kind + address + label). A submission that says nothing about
            // contacts (older or automated ones) leaves them alone, so it shows no difference.
            if (entryContacts != null && submission.HasContactsList)
            {
                static string Line(DirectoryManager.Data.Models.ContactItem c) =>
                    System.Net.WebUtility.HtmlEncode(DirectoryManager.Data.Helpers.ContactMethodHelper.Describe(c));
                var entryLines = entryContacts.Select(Line).ToList();
                var submissionLines = submission.Contacts.Select(Line).ToList();
                var addedContacts = submissionLines.Where(x => !entryLines.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
                var removedContacts = entryLines.Where(x => !submissionLines.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
                if (addedContacts.Count > 0 || removedContacts.Count > 0)
                {
                    static string JoinLines(List<string> list) => list.Count == 0 ? "<i>(none)</i>" : string.Join("<br>", list);
                    differences.Add(
                        "<p><strong>Contact methods:</strong><br>" +
                        $"<em>Added:</em><br> {JoinLines(addedContacts)}<br>" +
                        $"<em>Removed:</em><br> {JoinLines(removedContacts)}</p>");
                }
            }

            if (differences.Count > 0)
            {
                return string.Join(Environment.NewLine, differences);
            }

            return $"<p>{NoDifferencesText}</p>";
        }
    }
}