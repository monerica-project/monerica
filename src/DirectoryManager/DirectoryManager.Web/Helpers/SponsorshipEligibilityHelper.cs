using System.Globalization;
using DirectoryManager.Common.Constants;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Pure, testable sponsorship-eligibility rules. A listing may sponsor only when it is
    /// Verified, AND has been in the directory for at least the minimum number of days, AND (if it
    /// has rated reviews) averages at least the minimum rating. No exceptions: renewals and past
    /// sponsors follow the same rules, because the public pages promise visitors exactly that.
    /// Extracted from SponsorshipController so the rules can be unit-tested directly.
    /// </summary>
    public static class SponsorshipEligibilityHelper
    {
        /// <summary>Whole days a listing has been in the directory (never negative; 0 for an unknown/min date).</summary>
        public static int ComputeAgeDays(DateTime createDateUtc, DateTime nowUtc)
        {
            if (createDateUtc == DateTime.MinValue)
            {
                return 0;
            }

            var days = (int)Math.Floor((nowUtc - createDateUtc).TotalDays);
            return days < 0 ? 0 : days;
        }

        /// <summary>
        /// Is the rating good enough? No rated reviews is fine; an average below the minimum is not.
        /// </summary>
        public static bool RatingAllowsSponsoring(double? averageRating) =>
            averageRating is not double avg || avg >= IntegerConstants.MinimumRatingToSponsor;

        /// <summary>
        /// THE rule: every requirement this listing misses, in order (status, time listed, rating).
        /// Empty = it may buy or renew. Checkout, the "Advertise here" buttons, sponsorship search,
        /// waitlists and video sponsorship all go through here; change a requirement here only
        /// (and its wording in _TrustRules.cshtml).
        /// </summary>
        public static List<(SponsorRequirement Requirement, string Short, string Full)> Missing(
            DirectoryStatus status, DateTime createDateUtc, double? averageRating, int minimumDaysListed, DateTime nowUtc)
        {
            var missing = new List<(SponsorRequirement, string, string)>();

            if (status != DirectoryStatus.Verified)
            {
                missing.Add((
                    SponsorRequirement.Verified,
                    status.ToString(),
                    $"Status is {status}. Listing must be Verified (green checkmark) to sponsor."));
            }

            var daysLeft = minimumDaysListed - ComputeAgeDays(createDateUtc, nowUtc);
            if (createDateUtc == DateTime.MinValue)
            {
                missing.Add((SponsorRequirement.DaysListed, "age unknown", "Listing age is unknown (missing create date)."));
            }
            else if (daysLeft > 0)
            {
                var days = $"day{(daysLeft == 1 ? string.Empty : "s")}";
                missing.Add((
                    SponsorRequirement.DaysListed,
                    $"{daysLeft} {days} to go",
                    $"Listing is too new. A listing must be in the directory at least {minimumDaysListed} days to sponsor — {daysLeft} more {days} to go."));
            }

            if (!RatingAllowsSponsoring(averageRating))
            {
                // Two decimals, so an average like 2.96 is never described as "3.0".
                var rating = averageRating!.Value.ToString("0.0#", CultureInfo.InvariantCulture);
                missing.Add((
                    SponsorRequirement.Rating,
                    $"rated {rating}",
                    $"Average review rating is {rating} out of 5. A listing with reviews must average at least {IntegerConstants.MinimumRatingToSponsor}.0 to sponsor."));
            }

            return missing;
        }

        /// <summary>Can this listing buy or renew a sponsorship right now? See <see cref="Missing"/>.</summary>
        public static bool CanBuy(DirectoryStatus status, DateTime createDateUtc, double? averageRating, int minimumDaysListed, DateTime nowUtc) =>
            Missing(status, createDateUtc, averageRating, minimumDaysListed, nowUtc).Count == 0;

        /// <summary>
        /// Can this listing buy this exact placement right now? Same rules as checkout and the
        /// "Advertise here" buttons: <see cref="CanBuy"/>, sponsorship not switched off for the
        /// subcategory it buys through, and the listing actually sits in that placement (main
        /// sponsor: any listing; category: its main subcategory's category; subcategory: its main
        /// or one of its additional subcategories). Returns a short reason when it can't.
        /// </summary>
        public static (bool Eligible, string? Reason) ForPlacement(
            SponsorshipType type,
            int? typeId,
            DirectoryStatus status,
            DateTime createDateUtc,
            int mainSubCategoryId,
            int? mainCategoryId,
            bool mainSponsorshipDisabled,
            IReadOnlyCollection<(int SubCategoryId, bool SponsorshipDisabled)> additionalSubcategories,
            double? averageRating,
            int minimumDaysListed,
            DateTime nowUtc)
        {
            var missing = Missing(status, createDateUtc, averageRating, minimumDaysListed, nowUtc);
            if (missing.Count > 0)
            {
                // Questionable / Scam / Removed: that status is the whole reason, the rest doesn't matter.
                return status is DirectoryStatus.Questionable or DirectoryStatus.Scam or DirectoryStatus.Removed
                    ? (false, status.ToString())
                    : (false, string.Join(" · ", missing.Select(m => m.Short)));
            }

            switch (type)
            {
                case SponsorshipType.MainSponsor:
                    return mainSponsorshipDisabled ? (false, "Sponsorship is off for its subcategory") : (true, null);

                case SponsorshipType.CategorySponsor:
                    if (mainSponsorshipDisabled)
                    {
                        return (false, "Sponsorship is off for its subcategory");
                    }

                    return typeId is int c && mainCategoryId == c ? (true, null) : (false, "Not in this category");

                case SponsorshipType.SubcategorySponsor:
                    if (typeId is not int sub)
                    {
                        return (false, "No subcategory given");
                    }

                    if (mainSubCategoryId == sub)
                    {
                        return mainSponsorshipDisabled ? (false, "Sponsorship is off for this subcategory") : (true, null);
                    }

                    foreach (var (altId, altDisabled) in additionalSubcategories)
                    {
                        if (altId == sub)
                        {
                            return altDisabled ? (false, "Sponsorship is off for this subcategory") : (true, null);
                        }
                    }

                    return (false, "Not in this subcategory");

                default:
                    return (false, "Unknown placement");
            }
        }

        /// <summary>
        /// True when sponsorship is off for the listing's main subcategory but on for at least one of
        /// its additional subcategories: it may then buy that subcategory's spot, and nothing else.
        /// </summary>
        public static bool OnlyViaAdditionalSubcategory(bool mainSponsorshipDisabled, IEnumerable<Subcategory?> additionalSubcategories) =>
            mainSponsorshipDisabled && additionalSubcategories.Any(s => s is { SponsorshipDisabled: false });

        /// <summary>
        /// Returns whether the listing may advertise, plus the human-readable reasons it can't.
        /// Reasons are ordered: status first, then age, then rating.
        /// </summary>
        public static (bool CanAdvertise, List<string> Reasons) CheckEligibility(
            DirectoryStatus status,
            DateTime createDateUtc,
            double? averageRating,
            int minimumDaysListed,
            DateTime nowUtc)
        {
            var reasons = Missing(status, createDateUtc, averageRating, minimumDaysListed, nowUtc).Select(m => m.Full).ToList();
            return (reasons.Count == 0, reasons);
        }
    }
}
