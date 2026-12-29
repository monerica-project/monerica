namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>One issue from the feed, with its full HTML.</summary>
    public sealed record NewsletterIssue(string Title, string Link, DateTime PublishedUtc, string Html);
}
