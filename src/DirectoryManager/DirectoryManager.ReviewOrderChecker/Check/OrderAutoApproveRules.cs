using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Reviews;

namespace DirectoryManager.ReviewOrderChecker.Check
{
    /// <summary>
    /// Decides in code whether a checked review may be published without a person looking at it.
    /// Stricter than "checks out": everything has to be certain. Anything short of that leaves the
    /// review for the moderator. The site applies its own rules on top (blocked terms, links).
    /// </summary>
    public static class OrderAutoApproveRules
    {
        public const decimal MinConfidence = 0.85m;

        public static (bool Ok, string Reason) Check(
            AiOrderCheckResult result,
            OrderVerdict v,
            LinkFacts facts,
            decimal? usd,
            bool sharedAddressWarning,
            DirectoryEntryReview review,
            DirectoryEntry entry)
        {
            if (result != AiOrderCheckResult.ChecksOut)
            {
                return (false, "the order did not check out");
            }

            if (review.IsOfficial)
            {
                return (false, "official reviews are handled by a person");
            }

            if (entry.DirectoryStatus is not (DirectoryStatus.Admitted or DirectoryStatus.Verified))
            {
                return (false, $"the listing's status is {entry.DirectoryStatus}");
            }

            if (!facts.OnListingSite || !v.OrderVisible || v.OrderStatus != OrderProofStatus.Completed)
            {
                return (false, "the page does not show a finished order on the listing's own site");
            }

            if (v.Confidence < MinConfidence)
            {
                return (false, $"the AI was not sure enough ({v.Confidence:0.00}, needs {MinConfidence:0.00})");
            }

            if (v.ReviewFitsOrder != "yes")
            {
                return (false, "the review's details were not confirmed to match the order");
            }

            if (v.Issues.Count > 0)
            {
                return (false, "the check raised an issue: " + v.Issues[0]);
            }

            if (facts.ReusedOnReviewId is { } other)
            {
                return (false, $"the same order link is on review #{other}");
            }

            if (sharedAddressWarning)
            {
                return (false, "the receiving address was also given by a different reviewer");
            }

            if (usd is null or <= 0)
            {
                return (false, "the order amount could not be worked out");
            }

            if (review.Rating is null || string.IsNullOrWhiteSpace(review.Body))
            {
                return (false, "the review has no rating or no text");
            }

            if (entry.RequireReviewVerificationDetails && string.IsNullOrWhiteSpace(review.OrderProofContext))
            {
                return (false, "this listing requires verification details and none were given");
            }

            return (true, "finished order on the listing's own site, amounts and details match, nothing unusual");
        }
    }
}
