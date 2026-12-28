namespace DirectoryManager.Web.Activity
{
    /// <summary>Waiting-time figures for one row of the processing-time report (a type, a month or everything).</summary>
    public sealed record ProcessingTimeStats(
        int Submitted,
        int Handled,
        int PublishedWithoutReview,
        int Waiting,
        TimeSpan? Average,
        TimeSpan? Median,
        TimeSpan? Percentile90,
        TimeSpan? Longest,
        double? WithinDayShare,
        TimeSpan? OldestWaiting);
}
