using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;

namespace DirectoryManager.TermsWatcher.Watch
{
    /// <summary>
    /// Turns the AI's corrected values into a pending edit of the listing. The submission is a full
    /// copy of the listing with only the corrected fields changed, so approving it changes nothing
    /// else. A value the directory does not understand (unknown country, unknown option) is left
    /// out and reported, never guessed.
    /// </summary>
    public static class TermsSubmissionBuilder
    {
        /// <summary>
        /// Start of NoteToAdmin on every submission made here. It is not the site checker's
        /// "(automated submission)" marker on purpose: those are refreshed from the live listing on
        /// the review page, which would wipe the corrections proposed here.
        /// </summary>
        public const string NoteMarker = "[auto-terms-check]";

        public const string KycField = "kyc_policy";
        public const string CountriesField = "restricted_countries";
        public const string VpnField = "vpn_policy";
        public const string TorField = "tor_policy";
        public const string OtherField = "other_restrictions";

        public static readonly IReadOnlyList<string> FieldNames = new[] { KycField, CountriesField, VpnField, TorField, OtherField };

        /// <summary>
        /// Copies the listing onto <paramref name="submission"/> and applies the corrected values.
        /// </summary>
        /// <returns>One line per field that really changes ("KYC policy: RareKyc → MandatoryKyc"); empty when nothing usable was proposed.</returns>
        public static List<string> Apply(DirectoryEntry entry, IReadOnlyDictionary<string, string> fields, Submission submission, out List<string> ignored)
        {
            var changes = new List<string>();
            ignored = new List<string>();

            SubmissionContentMapper.CopyContentFields(entry, submission);
            submission.DirectoryEntryId = entry.DirectoryEntryId;
            submission.DirectoryStatus = entry.DirectoryStatus;
            submission.Note = entry.Note;
            submission.SubmissionStatus = SubmissionStatus.Pending;

            if (fields.TryGetValue(KycField, out var kycText))
            {
                if (Enum.TryParse<KycPolicy>(kycText, ignoreCase: true, out var kyc) && Enum.IsDefined(kyc) && kyc != KycPolicy.Unknown)
                {
                    var current = entry.KycPolicy ?? KycPolicy.NotStated;
                    if (kyc != current)
                    {
                        submission.KycPolicy = kyc;
                        changes.Add($"KYC policy: {current} → {kyc}");
                    }
                }
                else
                {
                    ignored.Add($"KYC policy \"{kycText}\" is not a known option");
                }
            }

            if (fields.TryGetValue(CountriesField, out var countriesText))
            {
                var input = countriesText.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : countriesText;
                if (ListingRestrictions.TryNormalizeCountries(input, out var normalized, out var unknown))
                {
                    var current = ListingRestrictions.NormalizeCountries(entry.RestrictedCountries);
                    if (!string.Equals(normalized, current, StringComparison.Ordinal))
                    {
                        submission.RestrictedCountries = normalized;
                        var before = ListingRestrictions.ParseCodes(current);
                        var after = ListingRestrictions.ParseCodes(normalized);
                        var added = after.Except(before).ToList();
                        var removed = before.Except(after).ToList();
                        changes.Add("Restricted countries: "
                            + (added.Count > 0 ? "add " + string.Join(", ", added) : string.Empty)
                            + (added.Count > 0 && removed.Count > 0 ? "; " : string.Empty)
                            + (removed.Count > 0 ? "remove " + string.Join(", ", removed) : string.Empty));
                    }
                }
                else
                {
                    ignored.Add("Restricted countries not changed: unknown country " + string.Join(", ", unknown));
                }
            }

            if (fields.TryGetValue(VpnField, out var vpnText))
            {
                if (Enum.TryParse<VpnPolicy>(vpnText, ignoreCase: true, out var vpn) && Enum.IsDefined(vpn))
                {
                    if (vpn != entry.VpnPolicy)
                    {
                        submission.VpnPolicy = vpn;
                        changes.Add($"VPN policy: {entry.VpnPolicy} → {vpn}");
                    }
                }
                else
                {
                    ignored.Add($"VPN policy \"{vpnText}\" is not a known option");
                }
            }

            if (fields.TryGetValue(TorField, out var torText))
            {
                if (Enum.TryParse<TorPolicy>(torText, ignoreCase: true, out var tor) && Enum.IsDefined(tor))
                {
                    var conflict = ListingRestrictions.TorConflictError(tor, entry.Link, entry.Link2, entry.Link3);
                    if (conflict != null)
                    {
                        ignored.Add("Tor policy not changed: " + conflict);
                    }
                    else if (tor != entry.TorPolicy)
                    {
                        submission.TorPolicy = tor;
                        changes.Add($"Tor policy: {entry.TorPolicy} → {tor}");
                    }
                }
                else
                {
                    ignored.Add($"Tor policy \"{torText}\" is not a known option");
                }
            }

            if (fields.TryGetValue(OtherField, out var otherText))
            {
                var other = ListingRestrictions.CleanOther(otherText);
                if (other != null && other.Length > ListingRestrictions.OtherRestrictionsMaxLength)
                {
                    other = other[..ListingRestrictions.OtherRestrictionsMaxLength];
                }

                if (!string.Equals(other, ListingRestrictions.CleanOther(entry.OtherRestrictions), StringComparison.Ordinal))
                {
                    submission.OtherRestrictions = other;
                    changes.Add($"Other restrictions: {other}");
                }
            }

            return changes;
        }

        /// <returns>The note the owner sees on the submission review page.</returns>
        public static string NoteToAdmin(string summary, IReadOnlyList<string> changes, IReadOnlyList<string> ignored)
        {
            var note = $"{NoteMarker} Monthly terms check. {summary.Trim()} Proposed: {string.Join("; ", changes)}.";
            if (ignored.Count > 0)
            {
                note += " Not applied: " + string.Join("; ", ignored) + ".";
            }

            return note.Length <= Submission.NoteToAdminDbMaxLength ? note : note[..(Submission.NoteToAdminDbMaxLength - 1)] + "…";
        }
    }
}
