using DirectoryManager.Data.Enums;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// What a submitter is told about their submission on its status page. Only the outcome
    /// is given, with one exception: a refusal because we could not confirm it accepts Monero says
    /// so, since that is something the submitter can fix. Review notes, every other reason for a
    /// refusal and whether it was treated as spam stay internal.
    /// </summary>
    public sealed record SubmissionPublicStatus(string Label, string Tone, string Message)
    {
        public const string ToneWaiting = "waiting";
        public const string ToneGood = "good";
        public const string ToneBad = "bad";

        public static SubmissionPublicStatus Describe(SubmissionStatus status, bool askedForRemoval, bool listingIsPublic, string? rejectionReasonKey = null)
        {
            switch (status)
            {
                case SubmissionStatus.Preview:
                    return new("Not sent yet", ToneWaiting, "This is still a draft. Nobody reviews it until you press \"Submit listing\" on the preview page.");
                case SubmissionStatus.Pending:
                    return new("Waiting for review", ToneWaiting, "We have your submission and review each one by hand. There is nothing more you need to do: check this page again later.");
                case SubmissionStatus.Approved when askedForRemoval:
                    return new("Approved", ToneGood, "Your request was approved and the listing was removed from the directory.");
                case SubmissionStatus.Approved when listingIsPublic:
                    return new("Approved", ToneGood, "Your submission was approved. It can take a few minutes for the change to show on every page.");
                case SubmissionStatus.Approved:
                    return new("Approved", ToneGood, "Your submission was approved.");
                case SubmissionStatus.Rejected when string.Equals(rejectionReasonKey, SubmissionDecision.NoMoneroReasonKey, StringComparison.OrdinalIgnoreCase):
                    return new("Not accepted", ToneBad, "We could not confirm that this business accepts Monero. If it does, submit it again with a link to a page on its own site that shows Monero as a payment option without needing an account.");
                case SubmissionStatus.Rejected:
                case SubmissionStatus.Removed:
                case SubmissionStatus.Spam:
                    return new("Not accepted", ToneBad, "We reviewed this submission and did not accept it. You are welcome to submit again with corrections.");
                default:
                    return new("Received", ToneWaiting, "We have your submission.");
            }
        }
    }
}
