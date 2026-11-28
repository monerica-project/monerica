namespace DirectoryManager.Web.Services.Implementations
{
    /// <summary>Settings for approving reviews without a person ("ReviewAutoApprove" section).</summary>
    public sealed class ReviewAutoApproveOptions
    {
        public const string SectionName = "ReviewAutoApprove";

        /// <summary>Off switch: false sends every review back to the moderator.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Most reviews approved this way in one UTC day; the rest wait for a person.</summary>
        public int DailyCap { get; set; } = 25;
    }
}
