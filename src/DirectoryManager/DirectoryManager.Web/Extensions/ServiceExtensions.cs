using BtcPayServer.API.Implementations;
using BtcPayServer.API.Interfaces;
using BtcPayServer.API.Models;
using DirectoryManager.Common.Interfaces;
using DirectoryManager.Data.Constants;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Extensions;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Implementations;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.FileStorage.Repositories.Implementations;
using DirectoryManager.FileStorage.Repositories.Interfaces;
using DirectoryManager.Services.Constants;
using DirectoryManager.Services.Implementations;
using DirectoryManager.Services.Interfaces;
using DirectoryManager.Services.Models;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Services.Implementations;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using NowPayments.API.Implementations;
using NowPayments.API.Interfaces;
using NowPayments.API.Models;

namespace DirectoryManager.Web.Extensions
{
    public static class ServiceExtensions
    {
        public static IServiceCollection AddApplicationServices(
            this IServiceCollection services,
            IConfiguration config)
        {
            // Session cookie hardening
            services.AddSession(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SameSite = SameSiteMode.Lax;

                // SameAsRequest, not Always: the .onion mirror is served over plain HTTP,
                // so an Always (Secure) cookie never round-trips there and breaks the
                // session (e.g. CAPTCHA). Clearnet is HTTPS-only (redirect + HSTS), so
                // this still yields a Secure cookie on clearnet.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

                // Default is 20 idle minutes, which expired submission drafts (bound to the
                // session) while people were still writing them.
                options.IdleTimeout = TimeSpan.FromHours(2);
            });

            services.AddResponseCaching();

            // 🔒 Global antiforgery: every unsafe (POST/PUT/PATCH/DELETE) action
            // is automatically validated. Mark webhook endpoints with
            // [IgnoreAntiforgeryToken] to allow third-party callbacks.
            services.AddControllersWithViews(options =>
            {
                options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            });

            services.AddRazorPages();
            services.AddMemoryCache();
            services.AddHttpContextAccessor();

            // Antiforgery cookie hardening
            services.AddAntiforgery(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;

                // SameAsRequest, not Always: the .onion mirror is served over plain HTTP.
                // An Always (Secure) antiforgery cookie is dropped over HTTP, so the token
                // is missing on POST and AutoValidateAntiforgeryToken rejects every form
                // submission from Tor. Clearnet stays HTTPS-only, so the cookie is still Secure there.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.HeaderName = "X-XSRF-TOKEN";
            });

            services.AddDbContext<ApplicationDbContext>(options =>
                DirectoryManager.Data.DbContextInfo.DbProvider.Configure(options, config));

            // Repos
            services.AddDbRepositories();

            // Captcha + Http
            services.Configure<CaptchaOptions>(config.GetSection("Captcha"));
            services.AddHttpClient();
            services.AddTransient<ICaptchaService, CaptchaService>();
            services.AddSingleton<ISubmissionLinkChecker, SubmissionLinkChecker>();

            // Lifetimes: CacheService should be Scoped (it uses a repo/DbContext)
            services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>()
                    .AddScoped<IUrlResolutionService, UrlResolutionService>();
            services.AddScoped<ICacheService, CacheService>();
            services.AddScoped<DirectoryManager.Web.Services.Implementations.RevenueOpportunityService>();
            services.AddScoped<DirectoryManager.Web.Services.Implementations.WaitlistEligibilityService>();
            services.AddScoped<IFeaturedListingBuilder, DirectoryManager.Web.Services.Implementations.FeaturedListingBuilder>();
            services.AddScoped<ISponsorableScopeService, DirectoryManager.Web.Services.Implementations.SponsorableScopeService>();

            // Domain registration date lookup (RDAP -> WHOIS fallback)
            services.AddHttpClient<IDomainRegistrationDateService, DomainRegistrationDateService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("DirectoryManager/1.0");
            });

            // Founded date from a listing's links (code-host APIs, domain registration, Wayback Machine).
            services.AddHttpClient<IFoundedDateLookupService, FoundedDateLookupService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("DirectoryManager/1.0");
            });

            // XMR/USD daily prices (MoneroMarketCap API) to value imported wallet donations.
            services.AddHttpClient<DirectoryManager.Web.Services.Pricing.XmrPriceHistoryClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(20);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("DirectoryManager/1.0");
            });

            services.AddScoped<ISponsorTickerService, SponsorTickerService>();
            services.AddScoped<IDonationPaymentService, DonationPaymentService>();

            // Safety net: records paid donations even when the BTCPay webhook never arrives.
            services.AddHostedService<DonationPaymentReconciler>();

            // Publish on change: queue changed public pages for the static mirror (monerica.com).
            services.Configure<DirectoryManager.Web.Models.StaticPublishing.StaticPublishOptions>(
                config.GetSection(DirectoryManager.Web.Models.StaticPublishing.StaticPublishOptions.SectionName));
            services.AddScoped<IStaticPublishService, StaticPublishService>();
            services.AddHostedService<StaticPublishBackgroundService>();

            // Email send log: stored message content and its retention (hourly prune).
            services.Configure<DirectoryManager.Web.Models.Emails.EmailSendLogOptions>(
                config.GetSection(DirectoryManager.Web.Models.Emails.EmailSendLogOptions.SectionName));
            services.AddHostedService<EmailSendLogContentPruneService>();
            services.AddScoped(sp => DirectoryManager.Web.Models.PageMetadata.For(
                sp.GetRequiredService<IHttpContextAccessor>().HttpContext));
            services.AddTransient<IPgpService, PgpService>();
            // Site file storage now lives on Bunny.net Edge Storage (was Azure Blob).
            // Files keep the same "directorycontent/<path>" layout, so cdn.monerica.com
            // URLs are unchanged. Credentials come from the "BunnyStorage" config section
            // (generated into appsettings.Production.json from deploy-config.sh).
            services.AddSingleton<ISiteFilesRepository>(_ =>
            {
                var zone = config["BunnyStorage:StorageZoneName"];
                var key = config["BunnyStorage:AccessKey"];
                var host = config["BunnyStorage:StorageHostname"];

                if (string.IsNullOrWhiteSpace(zone) || string.IsNullOrWhiteSpace(key))
                {
                    throw new InvalidOperationException(
                        "Missing BunnyStorage configuration (StorageZoneName / AccessKey). " +
                        "Set the BunnyStorage section in appsettings or the deploy config.");
                }

                return new BunnySiteFilesRepository(zone, key, host);
            });
            services.AddScoped<IRssFeedService, RssFeedService>();
            services.AddScoped<IDirectoryEntriesAuditService, DirectoryEntriesAuditService>();

            // EmailService: sync DI factory, block on async at the edge.
            // SendGrid credentials come from configuration (the "SendGrid" section of
            // appsettings.json / appsettings.{env}.json), bound once at startup.
            // EmailSettings (unsubscribe) still come from the DB-backed snippet cache.
            var sendGridConfig = config.GetSection("SendGrid").Get<SendGridConfig>()
                ?? throw new InvalidOperationException(
                    "SendGrid configuration section is missing. Add a \"SendGrid\" section to appsettings.");

            services.AddScoped<IEmailService>(provider =>
            {
                var cacheService = provider.GetRequiredService<ICacheService>();

                var emailSettings = new EmailSettings
                {
                    UnsubscribeUrlFormat = cacheService.GetSnippetAsync(SiteConfigSetting.EmailSettingUnsubscribeUrlFormat).GetAwaiter().GetResult(),
                    UnsubscribeEmail = cacheService.GetSnippetAsync(SiteConfigSetting.EmailSettingUnsubscribeEmail).GetAwaiter().GetResult(),
                };

                return new EmailService(sendGridConfig, emailSettings, provider.GetRequiredService<IServiceScopeFactory>(), EmailSendSource.Web);
            });

            // Checks the signed one-click unsubscribe links the email jobs put in List-Unsubscribe.
            // Same key derivation as EmailService (from the shared SendGrid API key).
            services.AddSingleton(new UnsubscribeTokenSigner(sendGridConfig.ApiKey));

            services.AddScoped<ISearchBlacklistCache, Services.SearchBlacklistCache>();

            // NOWPayments + BTCPay Server: settings come from the "PaymentProcessors" configuration
            // section (appsettings), not the database. See PaymentProcessorSettings.
            services.AddScoped<INowPaymentsService>(provider =>
                new NowPaymentsService(PaymentProcessorSettings.GetNowPayments(config)));

            // Registered once as the concrete class, then aliased to both interfaces
            // so each scope gets ONE instance serving IBtcPayServerService AND IRateConversionService.
            services.AddScoped<BtcPayServerService>(provider =>
                new BtcPayServerService(PaymentProcessorSettings.GetBtcPayServer(config)));

            services.AddScoped<IBtcPayServerService>(sp => sp.GetRequiredService<BtcPayServerService>());
            services.AddScoped<IRateConversionService>(sp => sp.GetRequiredService<BtcPayServerService>());

            // Separate BTCPay store for video sponsorships (null client until configured).
            services.AddScoped<IVideoSponsorPaymentGateway, VideoSponsorPaymentGateway>();
            services.AddScoped<IVideoSponsorOrderProcessor, VideoSponsorOrderProcessor>();
            services.AddScoped<ISponsoredListingActivator, SponsoredListingActivator>();

            // Payments that reach BTCPay after the invoice timer ran out: accepted automatically
            // (webhook + a 5-minute pass) so the owner does not have to mark them settled by hand.
            services.AddScoped<ISponsorLatePaymentService, SponsorLatePaymentService>();
            services.AddHostedService<SponsorLatePaymentSweeper>();
            services.AddHostedService<PaidExpiredInvoiceCloser>();

            services.AddScoped<ISearchBlacklistRepository, SearchBlacklistRepository>();
            services.AddScoped<IMarketingEmailContactRepository, MarketingEmailContactRepository>();
            services.AddScoped<IChurnService, ChurnService>();
            services.AddScoped<IUserContentModerationService, UserContentModerationService>();

            // Approves reviews whose order the AI order check fully confirmed (see the class).
            services.AddHostedService<DirectoryManager.Web.Services.Implementations.ReviewAutoApprover>();
            services.AddScoped<AdminLoginService>(); // admin login: password + optional TOTP 2FA

            services.Configure<RouteOptions>(options => options.LowercaseUrls = true);

            services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                // 🔒 Lockout
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                // Password policy for ADMIN accounts (current Identity defaults made explicit +
                // stronger min length). Member accounts use MemberAccountRules instead
                // (MemberAwarePasswordValidator picks the rule by role).
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = true;

                // User. Member accounts have no email at all, so Identity must not demand one.
                options.User.RequireUniqueEmail = false;
            })
                .AddEntityFrameworkStores<ApplicationDbContext>()
                .AddDefaultTokenProviders();

            // 🔒 Auth cookie hardening
            // Re-check the security stamp every minute (default 30): after a sign-out, password
            // change or two-factor change, an old copy of the admin cookie stops working at once.
            services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));

            services.ConfigureApplicationCookie(options =>
            {
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);   // was FromHours(8)
                options.SlidingExpiration = true;                 // renews on activity, so active use never expires
                options.LoginPath = "/account/login";
                options.LogoutPath = "/account/logout";

                // A signed-in account without the Admin role is sent to the admin login (no
                // AccessDenied page exists).
                options.AccessDeniedPath = "/account/login";
            });

            // Admin-only policy (+ fail-closed default policy) and the separate member sign-in.
            services.AddMemberAccounts();

            return services;
        }
    }
}