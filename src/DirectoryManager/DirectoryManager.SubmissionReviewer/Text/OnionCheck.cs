namespace DirectoryManager.SubmissionReviewer.Text
{
    /// <summary>Outcome of <see cref="OnionScan.Check"/>.</summary>
    public sealed record OnionCheck(OnionCheckState State, IReadOnlyList<string> Lines);
}
