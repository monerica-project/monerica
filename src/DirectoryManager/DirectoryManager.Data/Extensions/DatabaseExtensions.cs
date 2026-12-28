using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Repositories.Implementations;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace DirectoryManager.Data.Extensions
{
    public static class DatabaseExtensions
    {
        /// <summary>
        /// Adds all database repositories to the service collection.
        /// </summary>
        /// <param name="services">IServiceCollection.</param>
        /// <returns>IServiceCollection as extension.</returns>
        public static IServiceCollection AddDbRepositories(this IServiceCollection services)
        {
            // Register ApplicationDbContext as IApplicationDbContext
            services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());

            // Sponsorship repositories
            services.AddScoped<ISponsoredListingInvoiceRepository, SponsoredListingInvoiceRepository>();
            services.AddScoped<ISponsoredListingRepository, SponsoredListingRepository>();
            services.AddScoped<ISponsoredListingReservationRepository, SponsoredListingReservationRepository>();
            services.AddScoped<ISponsoredListingOfferRepository, SponsoredListingOfferRepository>();
            services.AddScoped<ISponsoredListingOpeningNotificationRepository, SponsoredListingOpeningNotificationRepository>();

            // Email repositories
            services.AddScoped<IEmailSubscriptionRepository, EmailSubscriptionRepository>();
            services.AddScoped<IEmailMessageRepository, EmailMessageRepository>();
            services.AddScoped<IEmailCampaignMessageRepository, EmailCampaignMessageRepository>();
            services.AddScoped<IEmailCampaignRepository, EmailCampaignRepository>();
            services.AddScoped<IEmailCampaignSubscriptionRepository, EmailCampaignSubscriptionRepository>();
            services.AddScoped<ISentEmailRecordRepository, SentEmailRecordRepository>();
            services.AddScoped<IEmailSendLogRepository, EmailSendLogRepository>();
            services.AddScoped<IEmailSendLogContentRepository, EmailSendLogContentRepository>();

            // Other repositories
            services.AddScoped<ISubmissionRepository, SubmissionRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<ISubcategoryRepository, SubcategoryRepository>();
            services.AddScoped<IDirectoryEntryRepository, DirectoryEntryRepository>();
            services.AddScoped<IDirectoryEntriesAuditRepository, DirectoryEntriesAuditRepository>();
            services.AddScoped<IDirectoryEntrySelectionRepository, DirectoryEntrySelectionRepository>();
            services.AddScoped<IExcludeUserAgentRepository, ExcludeUserAgentRepository>();
            services.AddScoped<IContentSnippetRepository, ContentSnippetRepository>();
            services.AddScoped<ISubmissionBlockedTermRepository, SubmissionBlockedTermRepository>();
            services.AddScoped<ISubmissionBlockedDomainRepository, SubmissionBlockedDomainRepository>();
            services.AddScoped<ITagRepository, TagRepository>();
            services.AddScoped<IDirectoryEntryTagRepository, DirectoryEntryTagRepository>();
            services.AddScoped<ISearchLogRepository, SearchLogRepository>();
            services.AddScoped<IDirectoryFilterLogRepository, DirectoryFilterLogRepository>();
            services.AddScoped<IAiCallLogRepository, AiCallLogRepository>();
            services.AddScoped<ISponsorInterestLogRepository, SponsorInterestLogRepository>();
            services.AddScoped<IRevenueOpportunityRepository, RevenueOpportunityRepository>();
            services.AddScoped<IDirectoryEntryReviewRepository, DirectoryEntryReviewRepository>();
            services.AddScoped<IVerificationRequestRepository, VerificationRequestRepository>();
            services.AddScoped<IProblemReportRepository, ProblemReportRepository>();
            services.AddScoped<ISiteActivityRepository, SiteActivityRepository>();
            services.AddScoped<IProcessingTimeRepository, ProcessingTimeRepository>();
            services.AddScoped<IVideoSponsorshipRepository, VideoSponsorshipRepository>();
            services.AddScoped<IReviewerKeyRepository, ReviewerKeyRepository>();

            services.AddScoped<IDirectoryEntryReviewCommentRepository, DirectoryEntryReviewCommentRepository>();
            services.AddScoped<IAdditionalLinkRepository, AdditionalLinkRepository>();
            services.AddScoped<IDirectoryEntryAdditionalSubcategoryRepository, DirectoryEntryAdditionalSubcategoryRepository>();
            services.AddScoped<IDirectoryEntryGuaranteeRepository, DirectoryEntryGuaranteeRepository>();
            services.AddScoped<IDirectoryEntryContactRepository, DirectoryEntryContactRepository>();
            services.AddScoped<ISiteCheckStatusRepository, SiteCheckStatusRepository>();

            services.AddScoped<IReviewTagRepository, ReviewTagRepository>();
            services.AddScoped<IDirectoryEntryReviewTagRepository, DirectoryEntryReviewTagRepository>();

            services.AddScoped<IProcessorRepository, ProcessorRepository>();

            services.AddScoped<IDirectoryEntryReviewRaffleEntryRepository, DirectoryEntryReviewRaffleEntryRepository>();
            services.AddScoped<IAffiliateCommissionEarnedRepository, AffiliateCommissionEarnedRepository>();
            services.AddScoped<IOperatingCostRepository, OperatingCostRepository>();
            services.AddScoped<IWalletTransactionRepository, WalletTransactionRepository>();
            services.AddScoped<IRevenueRepository, RevenueRepository>();

            services.AddScoped<IRaffleRepository, RaffleRepository>();
            services.AddScoped<IStaticPublishRepository, StaticPublishRepository>();

            return services;
        }
    }
}