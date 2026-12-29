namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>One project the AI picked out of an issue.</summary>
    public sealed record FoundProject(string Name, string Url, string ProofUrl, string SourceCodeUrl, string Reason, bool Include);
}
