using DirectoryManager.Data.Enums;

namespace DirectoryManager.ReviewOrderChecker.Check
{
    public sealed record OrderDecision(AiOrderCheckResult Result, string Summary, IReadOnlyList<string> Notes);
}
