using DirectoryManager.Data.Enums;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// What a submitter is told about their submission on its status page. Only the outcome is
    /// given: review notes, the reason for a refusal and whether it was treated as spam stay internal.
    /// </summary>
    public sealed record SubmissionPublicStatus(string Label, string Tone, string Message)
    {
        public const string ToneWaiting = "waiting";
        public const string ToneGood = "good";
        public const string ToneBad = "bad";

        public static SubmissionPublicStatus Describe(SubmissionStatus status, bool askedForRemoval, bool listingIsPublic)
        {
            switch (status)
            {
                case SubmissionStatus.Preview:
                    return new ("Not sent yet", ToneWaiting, "This is still a draft. Nobody reviews it until you press \"Submit listing\" on the preview page.");
                case SubmissionStatus.Pending:
                    return new ("Waiting for review", ToneWaiting, "We have your submission and review each one by hand. There is nothing more you need to do: check this page again later.");
                case SubmissionStatus.Approved when askedForRemoval:
                    return new ("Approved", ToneGood, "Your request was approved and the listing was removed from the directory.");
                case SubmissionStatus.Approved when listingIsPublic:
                    return new ("Approved", ToneGood, "Your submission was approved. It can take a few minutes for the change to show on every page.");
                case SubmissionStatus.Approved:
                    return new ("Approved", ToneGood, "Your submission was approved.");
                case SubmissionStatus.Rejected:
                case SubmissionStatus.Removed:
                case SubmissionStatus.Spam:
                    return new ("Not accepted", ToneBad, "We reviewed this submission and did not accept it. You are welcome to submit again with corrections.");
                default:
                    return new ("Received", ToneWaiting, "We have your submission.");
            }
        }
    }
}
