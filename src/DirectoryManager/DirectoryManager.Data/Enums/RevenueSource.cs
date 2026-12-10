namespace DirectoryManager.Data.Enums
{
    // Every way the site earns money, as grouped on the admin revenue report.
    public enum RevenueSource
    {
        SiteSponsors = 1,
        VideoSponsorships = 2,
        AffiliateCommissions = 3,
        SubmissionReviews = 4,
        VerificationReviews = 5,
        ProblemReportReviews = 6,

        // Incoming payments to the Monero wallet, imported from Monero GUI CSV exports.
        WalletDonations = 7,
    }
}
