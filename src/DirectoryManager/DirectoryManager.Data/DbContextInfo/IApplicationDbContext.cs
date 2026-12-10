using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Emails;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.SponsoredListings;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.DbContextInfo
{
    public interface IApplicationDbContext : IDisposable
    {
        public DbSet<ApplicationUser> ApplicationUser { get; set; }
        public DbSet<ApplicationUserRole> ApplicationUserRole { get; set; }

        public DbSet<SubmissionBlockedTerm> SubmissionBlockedTerms { get; set; }
        public DbSet<SubmissionBlockedDomain> SubmissionBlockedDomains { get; set; }
        public DbSet<Category> Categories { get; set; }
        public DbSet<ContentSnippet> ContentSnippets { get; set; }
        public DbSet<DirectoryEntriesAudit> DirectoryEntriesAudit { get; set; }
        public DbSet<DirectoryEntry> DirectoryEntries { get; set; }
        public DbSet<DirectoryEntrySelection> DirectoryEntrySelections { get; set; }
        public DbSet<EmailCampaign> EmailCampaigns { get; set; }
        public DbSet<EmailCampaignMessage> EmailCampaignMessages { get; set; }
        public DbSet<EmailCampaignSubscription> EmailCampaignSubscriptions { get; set; }
        public DbSet<EmailMessage> EmailMessages { get; set; }
        public DbSet<EmailSubscription> EmailSubscriptions { get; set; }
        public DbSet<ExcludeUserAgent> ExcludeUserAgents { get; set; }
        public DbSet<LogEntry> LogEntries { get; set; }
        public DbSet<SentEmailRecord> SentEmailRecords { get; set; }
        public DbSet<EmailSendLog> EmailSendLogs { get; set; }
        public DbSet<EmailSendLogContent> EmailSendLogContents { get; set; }
        public DbSet<SponsoredListingOpeningNotification> SponsoredListingOpeningNotifications { get; set; }
        public DbSet<SponsoredListing> SponsoredListings { get; set; }
        public DbSet<SponsoredListingInvoice> SponsoredListingInvoices { get; set; }
        public DbSet<SponsoredListingOffer> SponsoredListingOffers { get; set; }
        public DbSet<SponsoredListingReservation> SponsoredListingReservations { get; set; }
        public DbSet<Submission> Submissions { get; set; }
        public DbSet<Subcategory> Subcategories { get; set; }
        public DbSet<Tag> Tags { get; set; }
        public DbSet<DirectoryEntryTag> DirectoryEntryTags { get; set; }

        public DbSet<DirectoryEntryAdditionalSubcategory> DirectoryEntryAdditionalSubcategories { get; set; }
        public DbSet<SearchLog> SearchLogs { get; set; }

        public DbSet<DirectoryFilterLog> DirectoryFilterLogs { get; set; }

        public DbSet<AiCallLog> AiCallLogs { get; set; }

        public DbSet<SponsorInterestLog> SponsorInterestLogs { get; set; }

        public DbSet<CloudflareCheckLog> CloudflareCheckLogs { get; set; }

        public DbSet<ListingPageView> ListingPageViews { get; set; }
        public DbSet<ReviewerKey> ReviewerKeys { get; set; }
        public DbSet<DirectoryEntryReview> DirectoryEntryReviews { get; set; }
        public DbSet<DirectoryManager.Data.Models.VerificationRequests.VerificationRequest> VerificationRequests { get; set; }
        public DbSet<DirectoryManager.Data.Models.ProblemReports.ProblemReport> ProblemReports { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOffer> VideoSponsorOffers { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoIdea> VideoIdeas { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrder> VideoSponsorOrders { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrderItem> VideoSponsorOrderItems { get; set; }
        DbSet<DirectoryEntryReviewComment> DirectoryEntryReviewComments { get; }

        DbSet<DirectoryManager.Data.Models.Reviews.DeletedReviewRecord> DeletedReviewRecords { get; }

        DbSet<ListingTermsSnapshot> ListingTermsSnapshots { get; }
        DbSet<DirectoryManager.Data.Models.Reviews.ReviewNotification> ReviewNotifications { get; }
        public DbSet<AffiliateCommissionEarned> AffiliateCommissionsEarned { get; set; }
        public DbSet<OperatingCost> OperatingCosts { get; set; }

        public DbSet<WalletTransaction> WalletTransactions { get; set; }
        public DbSet<SearchBlacklistTerm> SearchBlacklistTerms { get; set; }
        public DbSet<DirectoryManager.Data.Models.Emails.MarketingEmailContact> MarketingEmailContacts { get; set; }
        public DbSet<AdditionalLink> AdditionalLinks { get; set; }
        DbSet<DirectoryEntryGuarantee> DirectoryEntryGuarantees { get; }

        DbSet<DirectoryEntryContact> DirectoryEntryContacts { get; }
        public DbSet<ReviewTag> ReviewTags { get; set; }
        public DbSet<DirectoryEntryReviewTag> DirectoryEntryReviewTags { get; set; }
        public DbSet<Processor> Processors { get; set; }
        public DbSet<DirectoryEntryReviewRaffleEntry> DirectoryEntryReviewRaffleEntries { get; set; }
        DbSet<Raffle> Raffles { get; set; }

        DbSet<SiteCheckStatus> SiteCheckStatuses { get; set; }

        int SaveChanges();
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        object Set<T>();
    }
}