namespace DirectoryManager.SubmissionReviewer.Text
{
    /// <summary>What the onion check found.</summary>
    public enum OnionCheckState
    {
        NoOnion,
        SiteHasOnionNotSubmitted,
        Confirmed,
        Mismatch,
        NotFound,
        Unreadable,
        OnionOnly,
    }
}
