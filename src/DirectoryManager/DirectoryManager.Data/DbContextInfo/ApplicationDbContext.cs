using System.Reflection;
using System.Reflection.Emit;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.BaseModels;
using DirectoryManager.Data.Models.Emails;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.SponsoredListings;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.DbContextInfo
{
    public class ApplicationDbContext : ApplicationBaseContext<ApplicationDbContext>, IApplicationDbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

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
        public DbSet<Subcategory> Subcategories { get; set; }
        public DbSet<Submission> Submissions { get; set; }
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
        public DbSet<BlockedReviewerKey> BlockedReviewerKeys { get; set; } = null!;
        public DbSet<DirectoryEntryReview> DirectoryEntryReviews { get; set; }
        public DbSet<DirectoryManager.Data.Models.VerificationRequests.VerificationRequest> VerificationRequests { get; set; }
        public DbSet<DirectoryManager.Data.Models.ProblemReports.ProblemReport> ProblemReports { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOffer> VideoSponsorOffers { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoIdea> VideoIdeas { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrder> VideoSponsorOrders { get; set; }
        public DbSet<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrderItem> VideoSponsorOrderItems { get; set; }
        public DbSet<DirectoryEntryReviewComment> DirectoryEntryReviewComments { get; set; } = null!;

        public DbSet<DirectoryManager.Data.Models.Reviews.DeletedReviewRecord> DeletedReviewRecords { get; set; } = null!;

        public DbSet<ListingTermsSnapshot> ListingTermsSnapshots { get; set; } = null!;
        public DbSet<DirectoryManager.Data.Models.Reviews.ReviewNotification> ReviewNotifications { get; set; } = null!;
        public DbSet<SearchBlacklistTerm> SearchBlacklistTerms { get; set; }
        public DbSet<DirectoryManager.Data.Models.Emails.MarketingEmailContact> MarketingEmailContacts { get; set; }
        public DbSet<AdditionalLink> AdditionalLinks { get; set; }

        public DbSet<DirectoryEntryGuarantee> DirectoryEntryGuarantees { get; set; }

        public DbSet<DirectoryEntryContact> DirectoryEntryContacts { get; set; }
        public DbSet<ReviewTag> ReviewTags { get; set; }
        public DbSet<DirectoryEntryReviewTag> DirectoryEntryReviewTags { get; set; }
        public DbSet<SiteCheckStatus> SiteCheckStatuses { get; set; }
        public DbSet<DirectoryEntryReviewRaffleEntry> DirectoryEntryReviewRaffleEntries { get; set; }
        public DbSet<Processor> Processors { get; set; }
        public DbSet<AffiliateCommissionEarned> AffiliateCommissionsEarned { get; set; }
        public DbSet<OperatingCost> OperatingCosts { get; set; }
        public DbSet<WalletTransaction> WalletTransactions { get; set; }
        public DbSet<Raffle> Raffles { get; set; }

        public DbSet<DirectoryManager.Data.Models.StaticPublishing.StaticPublishQueueItem> StaticPublishQueueItems { get; set; } = null!;
        public DbSet<DirectoryManager.Data.Models.StaticPublishing.StaticPublishLogEntry> StaticPublishLogEntries { get; set; } = null!;

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            base.ConfigureConventions(configurationBuilder);

            // All DateTimes are UTC. Store them in 'timestamp with time zone' (the app and
            // SQL Server both hold UTC wall-clock), with a converter that stamps Kind=Utc so
            // there is no shift and no Npgsql Kind errors. Applies to DateTime and DateTime?;
            // DateTimeOffset keeps its own tz mapping.
            configurationBuilder.Properties<DateTime>()
                .HaveConversion<UtcDateTimeConverter>()
                .HaveColumnType("timestamp with time zone");
        }

        public override int SaveChanges()
        {
            this.SetDates();
            this.StripReviewEmoji();

            return base.SaveChanges();
        }

        public override Task<int> SaveChangesAsync(
            CancellationToken cancellationToken = default)
        {
            this.SetDates();
            this.StripReviewEmoji();

            return base.SaveChangesAsync(cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            ConfigureIndexes(builder);                // ✅ ALL HasIndex() calls
            ConfigureKeysAndRelationships(builder);   // ✅ keys + relationships only (no HasIndex)
            ConfigurePropertyMappings(builder);       // ✅ column types, max lengths, table names, etc. (no HasIndex)
            ConfigureAffiliateCommissionEarnedIndexes(builder);
            ConfigureVerificationRequests(builder);
            ConfigureProblemReports(builder);
            ConfigureVideoSponsorships(builder);
            ConfigureSiteCheckStatus(builder);
            ConfigureSubmissionPayment(builder);
            ConfigureStaticPublishing(builder);
        }

        private static void ConfigureStaticPublishing(ModelBuilder builder)
        {
            builder.Entity<DirectoryManager.Data.Models.StaticPublishing.StaticPublishQueueItem>(e =>
            {
                e.ToTable("StaticPublishQueue");
                e.HasKey(x => x.StaticPublishQueueItemId);
                e.HasIndex(x => x.Path).IsUnique().HasDatabaseName("IX_StaticPublishQueue_Path");
                e.HasIndex(x => x.RequestedUtc).HasDatabaseName("IX_StaticPublishQueue_RequestedUtc");
            });

            builder.Entity<DirectoryManager.Data.Models.StaticPublishing.StaticPublishLogEntry>(e =>
            {
                e.ToTable("StaticPublishLog");
                e.HasKey(x => x.StaticPublishLogEntryId);
                e.HasIndex(x => x.Path).HasDatabaseName("IX_StaticPublishLog_Path");
                e.HasIndex(x => x.PublishedUtc).HasDatabaseName("IX_StaticPublishLog_PublishedUtc");
            });
        }

        private static void ConfigureSubmissionPayment(ModelBuilder builder)
        {
            builder.Entity<Submission>(e =>
            {
                e.Property(x => x.PaidAmount).HasColumnType("numeric(18,8)");
                e.Property(x => x.PaidUsd).HasColumnType("numeric(18,2)");

                // gen_random_uuid() gives EVERY existing row a distinct value when the column
                // is added, so the unique index below won't clash; new rows set their own Guid
                // client-side, so this is just a fallback.
                e.Property(x => x.PaymentToken).HasDefaultValueSql("gen_random_uuid()");
                e.HasIndex(x => x.PaymentToken)
                 .IsUnique()
                 .HasDatabaseName("IX_Submissions_PaymentToken");
            });
        }

        private static void ConfigureSiteCheckStatus(ModelBuilder builder)
        {
            builder.Entity<SiteCheckStatus>(e =>
            {
                e.ToTable("SiteCheckStatuses");
                e.HasKey(x => x.SiteCheckStatusId);

                // One row per entry — the checker upserts on DirectoryEntryId.
                e.HasIndex(x => x.DirectoryEntryId)
                 .IsUnique()
                 .HasDatabaseName("IX_SiteCheckStatuses_DirectoryEntryId");
            });
        }

        // =========================================================
        // INDEXES (ALL HasIndex() CALLS LIVE HERE)
        // =========================================================
        private static void ConfigureVerificationRequests(ModelBuilder builder)
        {
            builder.Entity<DirectoryManager.Data.Models.VerificationRequests.VerificationRequest>(e =>
            {
                e.ToTable("VerificationRequests");
                e.HasKey(x => x.VerificationRequestId);
                e.Property(x => x.Comment).IsRequired();
                e.Property(x => x.SourceIpHash).HasMaxLength(64);

                e.HasOne(x => x.DirectoryEntry)
                 .WithMany()
                 .HasForeignKey(x => x.DirectoryEntryId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(x => new { x.Status, x.CreateDate, x.VerificationRequestId })
                 .HasDatabaseName("IX_VerificationRequests_Status_Create_Id");

                e.Property(x => x.PaidAmount).HasColumnType("numeric(18,8)");
                e.Property(x => x.PaidUsd).HasColumnType("numeric(18,2)");

                // gen_random_uuid() (core in PG13+) gives EVERY existing row a distinct
                // value when the column is added, so the unique index below won't clash;
                // new rows set their own Guid client-side, so this is just a fallback.
                e.Property(x => x.PaymentToken).HasDefaultValueSql("gen_random_uuid()");
                e.HasIndex(x => x.PaymentToken)
                 .IsUnique()
                 .HasDatabaseName("IX_VerificationRequests_PaymentToken");
            });
        }

        private static void ConfigureVideoSponsorships(ModelBuilder builder)
        {
            builder.Entity<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOffer>(e =>
            {
                e.ToTable("VideoSponsorOffers");
                e.Property(x => x.PriceUsd).HasColumnType("numeric(18,2)");
            });

            builder.Entity<DirectoryManager.Data.Models.VideoSponsorships.VideoIdea>(e =>
            {
                e.ToTable("VideoIdeas");
                e.HasIndex(x => new { x.Status, x.SortOrder, x.VideoIdeaId })
                 .HasDatabaseName("IX_VideoIdeas_Status_Sort_Id");
            });

            builder.Entity<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrder>(e =>
            {
                e.ToTable("VideoSponsorOrders");
                e.Property(x => x.UnitPrice).HasColumnType("numeric(18,2)");
                e.Property(x => x.OriginalAmount).HasColumnType("numeric(18,2)");
                e.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
                e.Property(x => x.DiscountAmount).HasColumnType("numeric(18,2)");
                e.Property(x => x.DemoCostUsd).HasColumnType("numeric(18,2)");
                e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
                e.Property(x => x.PaidAmount).HasColumnType("numeric(20,12)");
                e.Property(x => x.PaymentRate).HasColumnType("numeric(20,12)");

                e.HasOne(x => x.DirectoryEntry)
                 .WithMany()
                 .HasForeignKey(x => x.DirectoryEntryId)
                 .OnDelete(DeleteBehavior.Restrict);

                e.HasOne(x => x.VideoSponsorOffer)
                 .WithMany()
                 .HasForeignKey(x => x.VideoSponsorOfferId)
                 .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(x => x.InvoiceId)
                 .IsUnique()
                 .HasDatabaseName("IX_VideoSponsorOrders_InvoiceId");
                e.HasIndex(x => x.ProcessorInvoiceId)
                 .HasDatabaseName("IX_VideoSponsorOrders_ProcessorInvoiceId");
                e.HasIndex(x => new { x.PaymentStatus, x.CreateDate })
                 .HasDatabaseName("IX_VideoSponsorOrders_Status_Create");
            });

            builder.Entity<DirectoryManager.Data.Models.VideoSponsorships.VideoSponsorOrderItem>(e =>
            {
                e.ToTable("VideoSponsorOrderItems");
                e.Property(x => x.Price).HasColumnType("numeric(18,2)");

                e.HasOne(x => x.VideoSponsorOrder)
                 .WithMany(o => o.Items)
                 .HasForeignKey(x => x.VideoSponsorOrderId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(x => x.VideoIdea)
                 .WithMany()
                 .HasForeignKey(x => x.VideoIdeaId)
                 .OnDelete(DeleteBehavior.Restrict);
            });
        }

        private static void ConfigureProblemReports(ModelBuilder builder)
        {
            builder.Entity<DirectoryManager.Data.Models.ProblemReports.ProblemReport>(e =>
            {
                e.ToTable("ProblemReports");
                e.HasKey(x => x.ProblemReportId);
                e.Property(x => x.Comment).IsRequired();
                e.Property(x => x.SourceIpHash).HasMaxLength(64);

                e.HasOne(x => x.DirectoryEntry)
                 .WithMany()
                 .HasForeignKey(x => x.DirectoryEntryId)
                 .OnDelete(DeleteBehavior.Cascade);

                e.HasIndex(x => new { x.Status, x.CreateDate, x.ProblemReportId })
                 .HasDatabaseName("IX_ProblemReports_Status_Create_Id");

                e.Property(x => x.PaidAmount).HasColumnType("numeric(18,8)");
                e.Property(x => x.PaidUsd).HasColumnType("numeric(18,2)");

                e.Property(x => x.PaymentToken).HasDefaultValueSql("gen_random_uuid()");
                e.HasIndex(x => x.PaymentToken)
                 .IsUnique()
                 .HasDatabaseName("IX_ProblemReports_PaymentToken");
            });
        }

        private static void ConfigureIndexes(ModelBuilder builder)
        {
            // A PGP key can be linked to at most one member account (NULLs are not compared).
            builder.Entity<ApplicationUser>()
                .HasIndex(u => u.PgpFingerprint)
                .IsUnique()
                .HasDatabaseName("IX_AspNetUsers_PgpFingerprint");

            ConfigureSponsoredListingOpeningNotificationIndexes(builder);
            ConfigureSponsoredListingIndexes(builder);
            ConfigureDirectoryEntryIndexes(builder);
            ConfigureTagCategorySubcategoryIndexes(builder);

            ConfigureTrafficAndUserAgentIndexes(builder);
            ConfigureSponsoredListingInvoiceIndexes(builder);
            ConfigureSponsoredListingOfferIndexes(builder);
            ConfigureSponsoredListingReservationIndexes(builder);

            ConfigureEmailIndexes(builder);

            ConfigureReviewerAndReviewIndexes(builder);
            ConfigureAdditionalLinkIndexes(builder);

            ConfigureSearchBlacklistAndReviewTagIndexes(builder);

            ConfigureReviewCommentIndexes(builder);
            ConfigureReviewNotificationIndexes(builder);
            ConfigureDirectoryEntryTagIndexes(builder);

            ConfigureProcessorIndexes(builder);
            ConfigureRaffleEntryIndexes(builder);

            ConfigureRaffleIndexes(builder);
        }

        private static void ConfigureRaffleIndexes(ModelBuilder builder)
        {
            builder.Entity<Raffle>(e =>
            {
                e.HasIndex(x => x.IsEnabled)
                 .HasDatabaseName("IX_Raffle_IsEnabled");

                e.HasIndex(x => new { x.StartDate, x.EndDate })
                 .HasDatabaseName("IX_Raffle_StartEnd");

                e.HasIndex(x => x.Name)
                 .IsUnique()
                 .HasDatabaseName("UX_Raffle_Name");
            });

            // Entry -> Raffle relationship + supporting index on the FK
            builder.Entity<DirectoryEntryReviewRaffleEntry>()
                .HasIndex(x => x.RaffleId)
                .HasDatabaseName("IX_RaffleEntry_RaffleId");
        }

        private static void ConfigureRaffleEntryIndexes(ModelBuilder builder)
        {
            builder.Entity<DirectoryEntryReviewRaffleEntry>(e =>
            {
                // One entry per review - enforced at DB level
                e.HasIndex(x => x.DirectoryEntryReviewId)
                 .IsUnique()
                 .HasDatabaseName("UX_RaffleEntry_Review");

                // Fast status-based listing
                e.HasIndex(x => new { x.Status, x.CreateDate, x.DirectoryEntryReviewRaffleEntryId })
                 .HasDatabaseName("IX_RaffleEntry_Status_Create_Id");
            });
        }

        private static void ConfigureProcessorIndexes(ModelBuilder builder)
        {
            builder.Entity<Processor>()
                .HasIndex(x => x.Name)
                .IsUnique();
        }

        private static void ConfigureSponsoredListingOpeningNotificationIndexes(ModelBuilder builder)
        {
            builder.Entity<SponsoredListingOpeningNotification>()
                   .HasIndex(x => new { x.Email, x.SponsorshipType, x.TypeId, x.DirectoryEntryId });

            builder.Entity<SponsoredListingOpeningNotification>()
                   .HasIndex(x => new { x.SponsorshipType, x.TypeId, x.IsActive, x.IsReminderSent, x.SubscribedDate });

            builder.Entity<SponsoredListingOpeningNotification>()
                   .HasIndex(e => new { e.Email, e.SponsorshipType, e.TypeId, e.SubscribedDate })
                   .IsUnique()
                   .HasDatabaseName("IX_SponsoredListingOpeningNotification_Unique");

            // For GetSubscribers():
            // WHERE IsActive = 1 AND IsReminderSent = 0
            // ORDER BY SubscribedDate, SponsoredListingOpeningNotificationId
            builder.Entity<SponsoredListingOpeningNotification>()
                   .HasIndex(x => new { x.SubscribedDate, x.SponsoredListingOpeningNotificationId })
                   .HasDatabaseName("IX_SponsoredListingOpeningNotification_Queue")
                   .HasFilter("\"IsActive\" = TRUE AND \"IsReminderSent\" = FALSE")

                   // EF Core 10 + SqlServer supports INCLUDE columns
                   .IncludeProperties(x => new
                   {
                       x.Email,
                       x.SponsorshipType,
                       x.TypeId,
                       x.DirectoryEntryId
                   });
        }

        private static void ConfigureSponsoredListingIndexes(ModelBuilder builder)
        {
            builder.Entity<SponsoredListing>()
                   .HasIndex(e => new { e.CreateDate, e.UpdateDate });

            builder.Entity<SponsoredListing>()
                   .HasIndex(e => e.CampaignEndDate);

            // For GetActiveSponsorsByTypeAsync(type):
            // WHERE SponsorshipType = @type
            //   AND CampaignStartDate <= @now
            //   AND CampaignEndDate   >= @now
            // ORDER BY CampaignEndDate DESC, CampaignStartDate DESC
            builder.Entity<SponsoredListing>()
                   .HasIndex(x => new { x.SponsorshipType, x.CampaignEndDate, x.CampaignStartDate })
                   .HasDatabaseName("IX_SponsoredListings_Type_End_Start")

                   // EF Core 10 supports descending per-column
                   .IsDescending(false, true, true)
                   .IncludeProperties(x => new { x.DirectoryEntryId });

            // For GetAllActiveSponsorsAsync():
            // WHERE CampaignStartDate <= @now AND CampaignEndDate >= @now
            // ORDER BY CampaignEndDate DESC, CampaignStartDate DESC
            builder.Entity<SponsoredListing>()
                   .HasIndex(x => new { x.CampaignEndDate, x.CampaignStartDate })
                   .HasDatabaseName("IX_SponsoredListings_End_Start")
                   .IsDescending(true, true)
                   .IncludeProperties(x => new { x.DirectoryEntryId, x.SponsorshipType });

            // Helpful for includes/joins (often created automatically, but explicit is fine)
            builder.Entity<SponsoredListing>()
                   .HasIndex(x => x.DirectoryEntryId)
                   .HasDatabaseName("IX_SponsoredListings_DirectoryEntryId");
        }

        private static void ConfigureDirectoryEntryIndexes(ModelBuilder builder)
        {
            builder.Entity<DirectoryEntry>()
                   .HasIndex(e => e.DirectoryEntryKey)
                   .IsUnique();

            builder.Entity<DirectoryEntry>()
                   .HasIndex(e => e.Link)
                   .IsUnique();

            builder.Entity<DirectoryEntry>()
                   .HasIndex(e => e.SubCategoryId)
                   .HasDatabaseName("IX_DirectoryEntries_SubCategoryId");

            // ✅ Helps filtering out Removed quickly (sitemap / lists)
            builder.Entity<DirectoryEntry>()
                   .HasIndex(e => e.DirectoryStatus)
                   .HasDatabaseName("IX_DirectoryEntries_Status");

            // ✅ Helps “latest changed entries” / revision-based queries
            builder.Entity<DirectoryEntry>()
                   .HasIndex(e => new { e.UpdateDate, e.CreateDate })
                   .HasDatabaseName("IX_DirectoryEntries_Update_Create");
        }

        private static void ConfigureTagCategorySubcategoryIndexes(ModelBuilder builder)
        {
            builder.Entity<Tag>()
                   .HasIndex(t => t.Name)
                   .IsUnique();

            builder.Entity<Tag>()
                   .HasIndex(t => t.Key)
                   .IsUnique();

            builder.Entity<Category>()
                   .HasIndex(e => e.CategoryKey)
                   .IsUnique();

            builder.Entity<Subcategory>()
                   .HasIndex(e => new { e.SubCategoryKey, e.CategoryId })
                   .IsUnique();

            // Helps Include chain: DirectoryEntry -> SubCategory -> Category
            builder.Entity<Subcategory>()
                   .HasIndex(e => e.CategoryId)
                   .HasDatabaseName("IX_Subcategories_CategoryId");
        }

        private static void ConfigureTrafficAndUserAgentIndexes(ModelBuilder builder)
        {
            builder.Entity<ExcludeUserAgent>()
                   .HasIndex(e => e.UserAgent)
                   .IsUnique();
        }

        private static void ConfigureSponsoredListingInvoiceIndexes(ModelBuilder builder)
        {
            builder.Entity<SponsoredListingInvoice>()
                   .HasIndex(e => e.InvoiceId)
                   .IsUnique();

            builder.Entity<SponsoredListingInvoice>()
                   .HasIndex(i => new { i.DirectoryEntryId, i.PaymentStatus })
                   .HasDatabaseName("IX_Invoice_Dir_PaidStatus");
        }

        private static void ConfigureSponsoredListingOfferIndexes(ModelBuilder builder)
        {
            // One price per placement and length:
            //  - the standard price list for a type (no category, no subcategory),
            //  - a category page's own prices (category sponsor),
            //  - a subcategory page's own prices (subcategory sponsor).
            builder.Entity<SponsoredListingOffer>(eb =>
            {
                eb.HasIndex(e => new { e.SponsorshipType, e.Days })
                  .IsUnique()
                  .HasFilter("\"CategoryId\" IS NULL AND \"SubcategoryId\" IS NULL")
                  .HasDatabaseName("UX_Offer_Standard");

                eb.HasIndex(e => new { e.SponsorshipType, e.Days, e.CategoryId })
                  .IsUnique()
                  .HasFilter("\"CategoryId\" IS NOT NULL")
                  .HasDatabaseName("UX_Offer_Category");

                eb.HasIndex(e => new { e.SponsorshipType, e.Days, e.SubcategoryId })
                  .IsUnique()
                  .HasFilter("\"SubcategoryId\" IS NOT NULL")
                  .HasDatabaseName("UX_Offer_Subcategory");

                // Main = sitewide only; category prices belong to a category; subcategory prices
                // belong to a subcategory. Blocks the old "category price stored per subcategory".
                eb.ToTable(t => t.HasCheckConstraint(
                    "CK_Offer_Placement",
                    "(\"SponsorshipType\" = 1 AND \"CategoryId\" IS NULL AND \"SubcategoryId\" IS NULL)"
                    + " OR (\"SponsorshipType\" = 3 AND \"SubcategoryId\" IS NULL)"
                    + " OR (\"SponsorshipType\" = 2 AND \"CategoryId\" IS NULL)"));
            });
        }

        private static void ConfigureSponsoredListingReservationIndexes(ModelBuilder builder)
        {
            builder.Entity<SponsoredListingReservation>()
                   .HasIndex(e => e.ReservationGuid)
                   .IsUnique();

            builder.Entity<SponsoredListingReservation>()
                   .HasIndex(e => e.ExpirationDateTime);
        }

        private static void ConfigureEmailIndexes(ModelBuilder builder)
        {
            builder.Entity<EmailSendLog>()
                   .HasIndex(e => e.SentDate);

            builder.Entity<EmailSendLog>()
                   .HasIndex(e => new { e.SourceApplication, e.SentDate });

            builder.Entity<EmailSendLog>()
                   .HasOne(e => e.Content)
                   .WithMany()
                   .HasForeignKey(e => e.EmailSendLogContentId)
                   .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<EmailSendLog>()
                   .HasIndex(e => e.EmailSendLogContentId);

            builder.Entity<EmailSendLogContent>()
                   .HasIndex(e => e.ContentHash)
                   .IsUnique();

            builder.Entity<EmailSendLogContent>()
                   .HasIndex(e => e.LastUsedUtc);

            builder.Entity<EmailMessage>()
                   .HasIndex(e => e.EmailKey)
                   .IsUnique();

            builder.Entity<SentEmailRecord>()
                   .HasIndex(e => new { e.EmailSubscriptionId, e.EmailMessageId })
                   .IsUnique();

            builder.Entity<EmailSubscription>()
                   .HasIndex(e => e.IsSubscribed);

            builder.Entity<EmailSubscription>()
                   .HasIndex(e => e.Email)
                   .IsUnique();

            builder.Entity<EmailCampaignSubscription>()
                   .HasIndex(e => new { e.EmailCampaignId, e.IsActive });

            builder.Entity<EmailCampaignSubscription>()
                   .HasIndex(e => e.EmailSubscriptionId);

            builder.Entity<EmailCampaign>()
                   .HasIndex(e => e.EmailCampaignKey)
                   .IsUnique();
        }

        private static void ConfigureReviewerAndReviewIndexes(ModelBuilder builder)
        {
            builder.Entity<ReviewerKey>()
                   .HasIndex(x => x.Fingerprint)
                   .IsUnique();

            // Admin block list of PGP keys (one row per fingerprint; see BlockedReviewerKey).
            builder.Entity<BlockedReviewerKey>()
                   .HasIndex(x => x.Fingerprint)
                   .IsUnique()
                   .HasDatabaseName("IX_BlockedReviewerKeys_Fingerprint");

            builder.Entity<DirectoryEntryReview>(r =>
            {
                r.HasIndex(x => x.AuthorFingerprint);

                // ✅ Fast "approved reviews for entry ordered by date" (site page)
                // WHERE DirectoryEntryId=@id AND ModerationStatus=Approved
                // ORDER BY CreateDate, DirectoryEntryReviewId
                r.HasIndex(x => new { x.DirectoryEntryId, x.ModerationStatus, x.CreateDate, x.DirectoryEntryReviewId })
                 .HasDatabaseName("IX_Reviews_Entry_Mod_Create_Id");

                // ✅ Fast sitemap aggregation (group by entry) + filters
                // WHERE ModerationStatus=Approved GROUP BY DirectoryEntryId
                r.HasIndex(x => new { x.ModerationStatus, x.DirectoryEntryId })
                 .HasDatabaseName("IX_Reviews_Mod_Entry")
                 .IncludeProperties(x => new { x.CreateDate, x.UpdateDate });

                // ✅ Fast "pinned official reviews for entry"
                r.HasIndex(x => new { x.DirectoryEntryId, x.IsOfficial, x.ModerationStatus })
                 .HasDatabaseName("IX_Reviews_Entry_Official_Mod");

                // Optional: if you also frequently query by ModStatus alone:
                // r.HasIndex(x => x.ModerationStatus).HasDatabaseName("IX_Reviews_Mod");

                // Member reviews: "my reviews" and "one review per member per listing".
                r.HasIndex(x => new { x.AuthorUserId, x.DirectoryEntryId })
                 .HasDatabaseName("IX_Reviews_AuthorUser_Entry");
                r.HasOne<ApplicationUser>()
                 .WithMany()
                 .HasForeignKey(x => x.AuthorUserId)
                 .OnDelete(DeleteBehavior.SetNull);
            });
        }

        private static void ConfigureReviewCommentIndexes(ModelBuilder builder)
        {
            builder.Entity<DirectoryEntryReviewComment>(c =>
            {
                // ✅ Fast "approved comments for review ordered by date"
                // WHERE DirectoryEntryReviewId=@rid AND ModerationStatus=Approved
                // ORDER BY CreateDate, DirectoryEntryReviewCommentId
                c.HasIndex(x => new { x.DirectoryEntryReviewId, x.ModerationStatus, x.CreateDate, x.DirectoryEntryReviewCommentId })
                 .HasDatabaseName("IX_ReviewComments_Review_Mod_Create_Id");

                // ✅ Helps the sitemap join + aggregation patterns
                // WHERE ModerationStatus=Approved AND DirectoryEntryReviewId IN (...)
                c.HasIndex(x => new { x.ModerationStatus, x.DirectoryEntryReviewId })
                 .HasDatabaseName("IX_ReviewComments_Mod_Review")
                 .IncludeProperties(x => new { x.CreateDate, x.UpdateDate });

                // ✅ If you ever traverse threads (parent/children)
                c.HasIndex(x => x.ParentCommentId)
                 .HasDatabaseName("IX_ReviewComments_ParentCommentId");

                // Member replies ("my replies", per-day limits).
                c.HasIndex(x => x.AuthorUserId)
                 .HasDatabaseName("IX_ReviewComments_AuthorUser");

                // Admin "Users" page: PGP replies grouped / looked up by key.
                c.HasIndex(x => x.AuthorFingerprint)
                 .HasDatabaseName("IX_ReviewComments_AuthorFingerprint");
                c.HasOne<ApplicationUser>()
                 .WithMany()
                 .HasForeignKey(x => x.AuthorUserId)
                 .OnDelete(DeleteBehavior.SetNull);
            });
        }

        private static void ConfigureReviewNotificationIndexes(ModelBuilder builder)
        {
            builder.Entity<DirectoryManager.Data.Models.Reviews.ReviewNotification>(e =>
            {
                e.ToTable("ReviewNotifications");
                e.HasKey(x => x.ReviewNotificationId);
                e.Property(x => x.RecipientEmail).HasMaxLength(255);
                e.Property(x => x.LastError).HasMaxLength(1000);

                e.HasOne(x => x.DirectoryEntry)
                 .WithMany()
                 .HasForeignKey(x => x.DirectoryEntryId)
                 .OnDelete(DeleteBehavior.Cascade);

                // Poller pulls Pending rows to send.
                e.HasIndex(x => new { x.Status, x.ReviewNotificationId })
                 .HasDatabaseName("IX_ReviewNotifications_Status_Id");

                // Once-only per review / per comment (filtered unique — the other id is null).
                e.HasIndex(x => x.DirectoryEntryReviewId)
                 .IsUnique()
                 .HasFilter("\"DirectoryEntryReviewId\" IS NOT NULL")
                 .HasDatabaseName("UX_ReviewNotifications_ReviewId");

                e.HasIndex(x => x.DirectoryEntryReviewCommentId)
                 .IsUnique()
                 .HasFilter("\"DirectoryEntryReviewCommentId\" IS NOT NULL")
                 .HasDatabaseName("UX_ReviewNotifications_CommentId");
            });
        }

        private static void ConfigureDirectoryEntryTagIndexes(ModelBuilder builder)
        {
            builder.Entity<DirectoryEntryTag>()
                   .HasIndex(x => new { x.TagId, x.DirectoryEntryId })
                   .HasDatabaseName("IX_DirectoryEntryTags_Tag_Entry");
        }

        private static void ConfigureAdditionalLinkIndexes(ModelBuilder builder)
        {
            builder.Entity<AdditionalLink>()
                   .HasIndex(x => new { x.DirectoryEntryId, x.SortOrder })
                   .IsUnique();

            builder.Entity<DirectoryEntryContact>()
                   .HasIndex(x => new { x.DirectoryEntryId, x.SortOrder });

            builder.Entity<DirectoryEntryGuarantee>()
                   .HasIndex(x => new { x.DirectoryEntryId, x.SortOrder })
                   .IsUnique();
            builder.Entity<DirectoryEntryGuarantee>()
                   .Property(x => x.Link).HasMaxLength(500);
            builder.Entity<DirectoryEntryGuarantee>()
                   .Property(x => x.Amount).HasPrecision(38, 12); // 12 dp to hold full Monero precision
        }

        private static void ConfigureSearchBlacklistAndReviewTagIndexes(ModelBuilder builder)
        {
            builder.Entity<SearchBlacklistTerm>()
                   .HasIndex(e => e.Term)
                   .IsUnique();

            builder.Entity<SubmissionBlockedDomain>()
                   .HasIndex(e => e.Domain)
                   .IsUnique();

            builder.Entity<DirectoryManager.Data.Models.Emails.MarketingEmailContact>()
                   .HasIndex(e => e.Email)
                   .IsUnique();

            builder.Entity<DirectoryManager.Data.Models.Emails.MarketingEmailContact>()
                   .HasIndex(e => e.Token)
                   .IsUnique();

            builder.Entity<ReviewTag>()
                   .HasIndex(x => x.Slug)
                   .IsUnique();

            builder.Entity<ReviewTag>()
                   .Property(x => x.ReviewerSelectable)
                   .HasDefaultValue(true);
        }

        // =========================================================
        // KEYS + RELATIONSHIPS (NO HasIndex HERE)
        // =========================================================
        private static void ConfigureKeysAndRelationships(ModelBuilder builder)
        {
            builder.Entity<DirectoryEntryTag>()
                   .HasKey(et => new { et.DirectoryEntryId, et.TagId });

            builder.Entity<DirectoryEntryTag>()
                   .HasOne(et => et.DirectoryEntry)
                   .WithMany(de => de.EntryTags)
                   .HasForeignKey(et => et.DirectoryEntryId);

            builder.Entity<DirectoryEntryTag>()
                   .HasOne(et => et.Tag)
                   .WithMany(t => t.EntryTags)
                   .HasForeignKey(et => et.TagId);

            builder.Entity<DirectoryEntryAdditionalSubcategory>()
                   .HasOne(a => a.DirectoryEntry)
                   .WithMany(de => de.AdditionalSubcategories)
                   .HasForeignKey(a => a.DirectoryEntryId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<DirectoryEntryAdditionalSubcategory>()
                   .HasOne(a => a.SubCategory)
                   .WithMany()
                   .HasForeignKey(a => a.SubCategoryId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DirectoryEntryAdditionalSubcategory>()
                   .HasIndex(a => new { a.DirectoryEntryId, a.SubCategoryId })
                   .IsUnique();

            builder.Entity<DirectoryEntryAdditionalSubcategory>()
                   .HasIndex(a => a.SubCategoryId);

            builder.Entity<SponsoredListing>()
                   .HasOne(sl => sl.DirectoryEntry)
                   .WithMany()
                   .HasForeignKey(sl => sl.DirectoryEntryId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<SponsoredListing>()
                   .HasOne(sl => sl.SponsoredListingInvoice)
                   .WithOne(sli => sli.SponsoredListing)
                   .HasForeignKey<SponsoredListing>(sl => sl.SponsoredListingInvoiceId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DirectoryEntryReviewComment>()
                   .HasOne(x => x.DirectoryEntryReview)
                   .WithMany(r => r.Comments)
                   .HasForeignKey(x => x.DirectoryEntryReviewId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<DirectoryEntryReviewComment>()
                   .HasOne(x => x.ParentComment)
                   .WithMany(x => x.Children)
                   .HasForeignKey(x => x.ParentCommentId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DirectoryEntryReviewTag>()
                   .HasKey(x => new { x.DirectoryEntryReviewId, x.ReviewTagId });

            builder.Entity<DirectoryEntryReviewTag>()
                   .HasOne(x => x.DirectoryEntryReview)
                   .WithMany(r => r.ReviewTags)
                   .HasForeignKey(x => x.DirectoryEntryReviewId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<DirectoryEntryReviewTag>()
                   .HasOne(x => x.ReviewTag)
                   .WithMany(t => t.ReviewLinks)
                   .HasForeignKey(x => x.ReviewTagId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<DirectoryEntryReviewRaffleEntry>()
                   .HasOne(x => x.DirectoryEntryReview)
                   .WithMany()
                   .HasForeignKey(x => x.DirectoryEntryReviewId)
                   .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<OperatingCost>(oc =>
            {
                oc.HasIndex(x => x.PaidDate).HasDatabaseName("IX_OperatingCosts_PaidDate");
                oc.HasIndex(x => new { x.Category, x.PaidDate }).HasDatabaseName("IX_OperatingCosts_Category_PaidDate");
            });

            builder.Entity<WalletTransaction>(wt =>
            {
                wt.HasIndex(x => new { x.TxId, x.Direction, x.SubaddrAccount })
                  .IsUnique()
                  .HasDatabaseName("IX_WalletTransactions_TxId_Direction_Account");
                wt.HasIndex(x => x.OccurredUtc).HasDatabaseName("IX_WalletTransactions_OccurredUtc");
            });

            builder.Entity<AffiliateCommissionEarned>(ace =>
            {
                ace.HasOne(x => x.DirectoryEntry)
                   .WithMany()
                   .HasForeignKey(x => x.DirectoryEntryId)
                   .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<DirectoryEntryReviewRaffleEntry>()
                    .HasOne(x => x.Raffle)
                    .WithMany(r => r.Entries)
                    .HasForeignKey(x => x.RaffleId)
                    .OnDelete(DeleteBehavior.Restrict);
        }

        private static void ConfigureAffiliateCommissionEarnedIndexes(ModelBuilder builder)
        {
            builder.Entity<AffiliateCommissionEarned>(e =>
            {
                // Fast lookup of commissions per directory entry, ordered by date (for paging / totals views)
                e.HasIndex(x => new { x.DirectoryEntryId, x.CommissionDate })
                 .IsDescending(false, true)
                 .HasDatabaseName("IX_AffiliateCommissionEarned_Entry_Date");

                // Fast date-range reporting across all entries
                e.HasIndex(x => x.CommissionDate)
                 .IsDescending(true)
                 .HasDatabaseName("IX_AffiliateCommissionEarned_Date");

                // Optional: speed up transaction id lookups (dedup checks, etc.)
                e.HasIndex(x => x.TransactionId)
                 .HasDatabaseName("IX_AffiliateCommissionEarned_TransactionId")
                 .HasFilter("\"TransactionId\" IS NOT NULL");
            });
        }

        // =========================================================
        // PROPERTY / COLUMN MAPPINGS (NO HasIndex HERE)
        // =========================================================
        private static void ConfigurePropertyMappings(ModelBuilder builder)
        {
            builder.Entity<SponsoredListingInvoice>()
                   .Property(e => e.Amount)
                   .HasColumnType("decimal(20, 12)");

            builder.Entity<SponsoredListingInvoice>()
                   .Property(e => e.PaidAmount)
                   .HasColumnType("decimal(20, 12)");

            builder.Entity<SponsoredListingInvoice>()
                   .Property(e => e.OutcomeAmount)
                   .HasColumnType("decimal(20, 12)");

            builder.Entity<SponsoredListingInvoice>()
                   .Property(e => e.PaymentRate)
                   .HasColumnType("decimal(20, 12)");

            builder.Entity<SponsoredListingOffer>()
                   .Property(e => e.Price)
                   .HasColumnType("decimal(20, 12)");

            builder.Entity<ReviewerKey>(rk =>
            {
                rk.ToTable("ReviewerKeys");

                rk.Property(x => x.Fingerprint)
                  .HasMaxLength(64)
                  .IsRequired();

                rk.Property(x => x.PublicKeyBlock)

                  .IsRequired();

                rk.Property(x => x.Alias)
                  .HasMaxLength(64);
            });

            builder.Entity<AdditionalLink>(b =>
            {
                b.Property(x => x.Link).HasMaxLength(500);
            });

            builder.Entity<DirectoryEntryReview>(r =>
            {
                r.ToTable("DirectoryEntryReviews");
            });

            builder.Entity<DirectoryEntryReviewRaffleEntry>(e =>
            {
                e.ToTable("DirectoryEntryReviewRaffleEntries");
                e.Property(x => x.CryptoType).HasMaxLength(20).IsRequired();
                e.Property(x => x.CryptoAddress).HasMaxLength(512).IsRequired();
                e.Property(x => x.PaymentReference).HasMaxLength(256);
            });

            builder.Entity<Raffle>(e =>
            {
                e.ToTable("Raffles");
                e.Property(x => x.Name).HasMaxLength(200).IsRequired();
                e.Property(x => x.Description).HasMaxLength(1000);
            });
        }

        /// <summary>
        /// No emojis in reviews or replies, however they are saved (public form, member account,
        /// admin edit, API). Strips them from the visible text fields of every added or changed
        /// review and reply.
        /// </summary>
        private void StripReviewEmoji()
        {
            static string? Clean(string? value) =>
                string.IsNullOrEmpty(value) ? value : DirectoryManager.Utilities.Validation.UnicodeSanitizer.StripEmoji(value).Trim();

            foreach (var entry in this.ChangeTracker.Entries<DirectoryEntryReview>()
                .Where(e => e.State is EntityState.Added or EntityState.Modified))
            {
                var r = entry.Entity;
                r.Body = Clean(r.Body) ?? string.Empty;
                r.Title = Clean(r.Title);
                r.OrderProofContext = Clean(r.OrderProofContext);
            }

            foreach (var entry in this.ChangeTracker.Entries<DirectoryEntryReviewComment>()
                .Where(e => e.State is EntityState.Added or EntityState.Modified))
            {
                entry.Entity.Body = Clean(entry.Entity.Body) ?? string.Empty;
            }
        }

        private void SetDates()
        {
            foreach (var entry in this.ChangeTracker.Entries()
                .Where(x => (x.Entity is StateInfo) && x.State == EntityState.Added)
                .Select(x => (StateInfo)x.Entity))
            {
                if (entry.CreateDate == DateTime.MinValue)
                {
                    entry.CreateDate = DateTime.UtcNow;
                }
            }

            foreach (var entry in this.ChangeTracker.Entries()
                .Where(x => x.Entity is CreatedStateInfo && x.State == EntityState.Added)
                .Select(x => (CreatedStateInfo)x.Entity)
                .Where(x => x != null))
            {
                if (entry.CreateDate == DateTime.MinValue)
                {
                    entry.CreateDate = DateTime.UtcNow;
                }
            }

            foreach (var entry in this.ChangeTracker.Entries()
                .Where(x => x.Entity is StateInfo && x.State == EntityState.Modified)
                .Select(x => (StateInfo)x.Entity)
                .Where(x => x != null))
            {
                entry.UpdateDate = DateTime.UtcNow;
            }
        }

        object IApplicationDbContext.Set<T>()
        {
            var method = typeof(DbContext)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .First(m => m.Name == "Set"
                            && m.IsGenericMethodDefinition
                            && m.GetGenericArguments().Length == 1
                            && m.GetParameters().Length == 0);

            var generic = method.MakeGenericMethod(typeof(T));
            return generic.Invoke(this, null) !;
        }
    }
}