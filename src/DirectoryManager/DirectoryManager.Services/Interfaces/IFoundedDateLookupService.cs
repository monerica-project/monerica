namespace DirectoryManager.Services.Interfaces
{
    /// <summary>
    /// Works out a listing's founded date from its links, so submitters never type it in.
    /// Only admins can change it afterwards.
    /// </summary>
    public interface IFoundedDateLookupService
    {
        /// <summary>
        /// Tries each link in order and returns the first date found, or null when none of them
        /// gives one (onion-only, chat invites, social profiles nobody archived...). An admin then
        /// sets the date by hand.
        /// </summary>
        /// <returns>The date and a short note of where it came from, or null.</returns>
        Task<FoundedDateResult?> LookupAsync(IEnumerable<string?> links, CancellationToken ct = default);
    }

    public sealed class FoundedDateResult
    {
        public FoundedDateResult(DateOnly date, string source)
        {
            this.Date = date;
            this.Source = source;
        }

        /// <summary>Gets the founded date.</summary>
        public DateOnly Date { get; }

        /// <summary>Gets where it came from, e.g. "domain registration (example.com)".</summary>
        public string Source { get; }
    }
}
