namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>A listing or an earlier submission, reduced to what duplicate checks need.</summary>
    public sealed record KnownSite(string Label, string Name, IReadOnlyList<string> Urls);
}
