using System.Text;
using DirectoryManager.Common.Helpers;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Utilities.Helpers;
using DirectoryManager.Web.Models.ListingHistory;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Turns a set of full audit snapshots into a minimal, newest-first change
    /// timeline. Only fields that actually changed between consecutive snapshots
    /// are emitted; snapshots with no tracked changes are dropped entirely.
    /// User-id columns are intentionally never exposed.
    /// </summary>
    public static class ListingHistoryBuilder
    {
        public static ListingHistoryViewModel Build(
            int directoryEntryId,
            string entryName,
            string? listingUrl,
            IEnumerable<DirectoryEntriesAudit> audits,
            string link2Label,
            string link3Label)
        {
            var ordered = (audits ?? Enumerable.Empty<DirectoryEntriesAudit>())
                .OrderBy(a => a.UpdateDate ?? a.CreateDate)
                .ThenBy(a => a.DirectoryEntriesAuditId)
                .ToList();

            var revisions = new List<ListingHistoryRevision>();

            // Ordered, public-safe field set. Label + value selector.
            var fields = BuildFieldDefs(link2Label, link3Label);

            DirectoryManager.Data.Enums.CloudflareUsage? lastCloudflare = null;

            for (int i = 0; i < ordered.Count; i++)
            {
                var curr = ordered[i];
                var effective = curr.UpdateDate ?? curr.CreateDate;

                if (i == 0)
                {
                    lastCloudflare = curr.Cloudflare.IsShown() ? curr.Cloudflare : null;

                    // First snapshot = the listing being added.
                    revisions.Add(new ListingHistoryRevision
                    {
                        TimestampUtc = effective,
                        IsCreation = true,
                        Changes = new List<ListingFieldChange>()
                    });
                    continue;
                }

                var prev = ordered[i - 1];
                var changes = new List<ListingFieldChange>();

                foreach (var (label, selector) in fields)
                {
                    var oldVal = Normalize(selector(prev));
                    var newVal = Normalize(selector(curr));

                    // Compare on a canonical form so cosmetic edits (casing,
                    // punctuation, spacing) do not register as changes. The
                    // displayed values keep their original text.
                    if (!string.Equals(Canonicalize(oldVal), Canonicalize(newVal), StringComparison.Ordinal))
                    {
                        changes.Add(new ListingFieldChange
                        {
                            Field = label,
                            OldValue = string.IsNullOrEmpty(oldVal) ? null : oldVal,
                            NewValue = string.IsNullOrEmpty(newVal) ? null : newVal
                        });
                    }
                }

                // Cloudflare is set by a scheduled check, not by an edit: compare with the last known
                // answer, so snapshots taken before the first check never read as a change.
                if (curr.Cloudflare.IsShown())
                {
                    if (lastCloudflare is DirectoryManager.Data.Enums.CloudflareUsage before && before != curr.Cloudflare)
                    {
                        changes.Add(new ListingFieldChange
                        {
                            Field = "Cloudflare",
                            OldValue = EnumHelper.GetDescription(before),
                            NewValue = EnumHelper.GetDescription(curr.Cloudflare)
                        });
                    }

                    lastCloudflare = curr.Cloudflare;
                }

                // Skip revisions where nothing we track changed.
                if (changes.Count == 0)
                {
                    continue;
                }

                revisions.Add(new ListingHistoryRevision
                {
                    TimestampUtc = effective,
                    IsCreation = false,
                    Changes = changes
                });
            }

            // Newest first for display.
            revisions.Reverse();

            return new ListingHistoryViewModel
            {
                DirectoryEntryId = directoryEntryId,
                Name = entryName,
                ListingUrl = listingUrl,
                Revisions = revisions
            };
        }

        private static List<(string Label, Func<DirectoryEntriesAudit, string?> Selector)> BuildFieldDefs(
            string link2Label,
            string link3Label)
        {
            var l2 = string.IsNullOrWhiteSpace(link2Label) ? "Link 2" : link2Label.Trim();
            var l3 = string.IsNullOrWhiteSpace(link3Label) ? "Link 3" : link3Label.Trim();

            return new List<(string, Func<DirectoryEntriesAudit, string?>)>
            {
                ("Status",      a => a.DirectoryStatus.ToString()),
                ("KYC Policy",  a => a.KycPolicy.HasValue ? EnumHelper.GetDescription(a.KycPolicy.Value) : "Not Stated"),
                ("Name",        a => a.Name),
                ("Link",        a => a.Link),
                (l2,            a => a.Link2),
                (l3,            a => a.Link3),
                ("Video",       a => a.VideoLink),
                ("Proof",       a => a.ProofLink),
                ("Source Code", a => a.SourceCodeLink),
                ("Liquidity",   a => EnumHelper.GetDescription(a.Liquidity)),
                ("Rate type",   a => EnumHelper.GetDescription(a.RateType)),
                ("JavaScript",  a => EnumHelper.GetDescription(a.SiteJavaScript)),
                ("Countries not served", a => DirectoryManager.Data.Helpers.ListingRestrictions.ToInputText(a.RestrictedCountries)),
                ("VPN",         a => EnumHelper.GetDescription(a.VpnPolicy)),
                ("Tor",         a => EnumHelper.GetDescription(a.TorPolicy)),
                ("Other restrictions", a => a.OtherRestrictions),
                ("Subcategory", a => SubcategoryDisplay(a)),
                ("Street Address", a => a.StreetAddress),
                ("City", a => a.City),
                ("State/Region", a => a.StateRegion),
                ("Postal Code", a => a.PostalCode),
                ("Country",     a => CountryDisplay(a.CountryCode)),
                ("Founded",     a => a.FoundedDate?.ToString(DirectoryManager.Common.Constants.StringConstants.DateFormat)),
                ("Processor",   a => a.Processor),
                ("Description", a => a.Description),
                ("Note",        a => a.Note),
                ("PGP Key",     a => PgpFingerprintDisplay(a.PgpKey)),
            };
        }

        // Show only the fingerprint (thumbprint) of the PGP key, not the whole armored
        // block — so a change reads as a short before/after fingerprint instead of pages
        // of text. Returns null when there's no key (so "added"/"removed" render cleanly).
        private static string? PgpFingerprintDisplay(string? armored)
        {
            if (string.IsNullOrWhiteSpace(armored))
            {
                return null;
            }

            var fp = PgpFingerprintTools.GetFingerprintFromArmored(armored);
            return string.IsNullOrWhiteSpace(fp) ? "(unrecognized key)" : fp;
        }

        private static string? CountryDisplay(string? countryCode)
        {
            if (string.IsNullOrWhiteSpace(countryCode))
            {
                return null;
            }

            var code = countryCode.Trim();
            var name = CountryHelper.GetCountryName(code);
            return string.IsNullOrWhiteSpace(name) ? code : $"{name} ({code.ToUpperInvariant()})";
        }

        private static string? SubcategoryDisplay(DirectoryEntriesAudit a)
        {
            if (a.SubCategory == null)
            {
                return null;
            }

            var category = a.SubCategory.Category?.Name;
            return string.IsNullOrWhiteSpace(category)
                ? a.SubCategory.Name
                : CategoryFormatter.Format(category, a.SubCategory.Name);
        }

        private static string Normalize(string? value)
            => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

        /// <summary>
        /// Produces a comparison key that ignores cosmetic-only differences:
        /// case is folded, and every run of non-alphanumeric characters
        /// (punctuation, symbols, whitespace) collapses to a single space.
        /// So "Never Kyc... funds! Fast" and "Never KYC, ... funds. Fast"
        /// compare equal, while real wording changes still differ.
        /// Digits are preserved as separators, so "1.0" and "10" stay distinct.
        /// </summary>
        private static string Canonicalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(value.Length);
            var lastWasSpace = false;

            foreach (var ch in value)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                    lastWasSpace = false;
                }
                else if (sb.Length > 0 && !lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}