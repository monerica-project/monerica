using DirectoryManager.Data.Enums;

namespace DirectoryManager.Data.Models.TransferModels
{
    /// <summary>
    /// One thing a person submitted and what happened to it. HandledUtc is when an admin acted on it
    /// (approved, rejected, reviewed, dismissed); null while it is still waiting. PublishedWithoutReview
    /// marks items that went live at once with no moderation step, so they carry no waiting time.
    /// </summary>
    public sealed record ProcessingTimeItem(SiteActivityType Type, DateTime SubmittedUtc, DateTime? HandledUtc, bool PublishedWithoutReview = false);
}
