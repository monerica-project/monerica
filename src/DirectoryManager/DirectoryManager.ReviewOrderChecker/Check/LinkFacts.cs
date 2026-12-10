using DirectoryManager.Data.Enums;

namespace DirectoryManager.ReviewOrderChecker.Check
{
    /// <summary>Facts about the order link that were worked out in code before the AI was asked.</summary>
    public sealed record LinkFacts(bool OnListingSite, string OrderSite, int? ReusedOnReviewId, bool ReusedByOtherAuthor);
}
