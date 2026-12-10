using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Web.AppRules;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Extensions;
using DirectoryManager.Web.Middleware;
using DirectoryManager.Web.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// --migrate-only flag: run EF migrations and exit. Used by deploy script.
if (args.Contains("--migrate-only"))
{
    builder.Services.AddDbContext<ApplicationDbContext>(opts =>
        DirectoryManager.Data.DbContextInfo.DbProvider.Configure(opts, builder.Configuration));

    using var migrateApp = builder.Build();
    using var scope = migrateApp.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    Console.WriteLine("Applying migrations...");
    db.Database.Migrate();
    Console.WriteLine("Migrations complete.");
    return;
}

// Load application settings with TorPort fallback if missing
var appSettings = builder.Configuration.GetSection("ApplicationSettings").Get<ApplicationSettings>()
        ?? new ApplicationSettings { TorPort = IntegerConstants.DefaultAlternativePort };

// Configure Serilog logging. Errors go to the console (journald on the server); the old
// SQL Server "LogEntries" sink was removed because the site runs on PostgreSQL.
var logger = new LoggerConfiguration()
    .WriteTo.Console()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .CreateLogger();

builder.Logging.ClearProviders();
builder.Logging.AddSerilog(logger);

// Trust X-Forwarded-* headers from nginx so Request.Scheme/Host/IP are correct.
// Must be configured before Build() and applied as the FIRST middleware below.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // X-Forwarded-Host is NOT trusted: every nginx proxy here already sends the real Host,
    // and trusting it let any client rewrite the host used for sitemap URLs, redirects,
    // Tor detection and payment return URLs. (Audit 2026-11-11.)
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                             | ForwardedHeaders.XForwardedProto;

    // nginx is on loopback / private IP and we don't enumerate it, so clear the
    // default known-proxy list to accept the headers from any upstream.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Configure application services
builder.Services.AddApplicationServices(builder.Configuration);

// Write non-Latin text (Cyrillic, em dashes, arrows…) into pages as real characters instead of
// &#x...; codes. Only the default "allowed characters" list changes: < > & " ' are still
// always escaped, so this has no effect on XSS protection.
// Only the HTML encoder is replaced; URL and JavaScript encoding are unchanged.
builder.Services.AddSingleton<System.Text.Encodings.Web.HtmlEncoder>(
    System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All));

// Persist data protection keys outside the deploy dir so auth cookies survive deploys.
if (!builder.Environment.IsDevelopment())
{
    var keysDir = new DirectoryInfo(Environment.GetEnvironmentVariable("DATAPROTECTION_KEYS_DIR") ?? "/var/keys/dm-web");
    keysDir.Create();
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(keysDir)
        .SetApplicationName("dm-web");
}

// Loopback-only port for the static-site publisher's internal endpoints. nginx and Tor proxy to
// the public port only, so nothing from outside can reach this one (see InternalEndpointGuard).
var staticPublishOptions = builder.Configuration
    .GetSection(DirectoryManager.Web.Models.StaticPublishing.StaticPublishOptions.SectionName)
    .Get<DirectoryManager.Web.Models.StaticPublishing.StaticPublishOptions>()
    ?? new DirectoryManager.Web.Models.StaticPublishing.StaticPublishOptions();

// Configure Kestrel based on environment and certificate availability
builder.WebHost.ConfigureKestrel(options =>
{
    if (staticPublishOptions.InternalEndpointEnabled)
    {
        options.Listen(System.Net.IPAddress.Loopback, staticPublishOptions.InternalPort);
    }

    if (builder.Environment.IsDevelopment())
    {
        // Development ports for Visual Studio debugging with HTTPS
        options.ListenLocalhost(IntegerConstants.DefaultDebuggingHttpPort); // HTTP
        options.ListenLocalhost(IntegerConstants.DefaultDebuggingHttpsPort, listenOptions => listenOptions.UseHttps()); // HTTPS
    }
    else
    {
        // Check if a certificate path is configured for production
        if (builder.Configuration.GetValue<string>("Kestrel:Certificates:Default:Path") != null)
        {
            options.ListenAnyIP(IntegerConstants.DefaultRemoteHttpPort); // HTTP for redirection purposes
            options.ListenAnyIP(IntegerConstants.DefaultRemoteHttpsPort, listenOptions => listenOptions.UseHttps()); // HTTPS
        }
        else
        {
            // No certificate available
            options.ListenAnyIP(IntegerConstants.DefaultRemoteHttpPort); // HTTP
            options.ListenAnyIP(appSettings.TorPort); // HTTP for Tor
        }
    }
});

var app = builder.Build();

// Links to this site's own domain and subdomains (the blog) inside descriptions and notes stay
// followable. The domain comes from the canonical domain setting; best-effort, never fatal.
using (var domainScope = app.Services.CreateScope())
{
    try
    {
        var domainDb = domainScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var canonicalDomain = domainDb.ContentSnippets
            .Where(s => s.SnippetType == DirectoryManager.Data.Enums.SiteConfigSetting.CanonicalDomain)
            .Select(s => s.Content)
            .FirstOrDefault();
        DirectoryManager.DisplayFormatting.Helpers.ContentSanitizer.SetOwnDomain(canonicalDomain);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Could not read the canonical domain for link handling.");
    }
}

// One-time cleanup: strip emojis out of any existing review replies/comments (now disallowed).
// Runs on startup and is idempotent — after the first pass nothing needs changing. Best-effort:
// a failure here must never stop the app from starting.
using (var emojiScope = app.Services.CreateScope())
{
    try
    {
        var emojiDb = emojiScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var comments = emojiDb.DirectoryEntryReviewComments
            .Select(c => new { c.DirectoryEntryReviewCommentId, c.Body })
            .ToList();
        foreach (var c in comments)
        {
            if (string.IsNullOrEmpty(c.Body))
            {
                continue;
            }

            var cleaned = DirectoryManager.Utilities.Validation.UnicodeSanitizer.StripEmoji(c.Body);
            if (!string.Equals(cleaned, c.Body, StringComparison.Ordinal))
            {
                emojiDb.Database.ExecuteSqlRaw(
                    "UPDATE \"DirectoryEntryReviewComments\" SET \"Body\" = {0} WHERE \"DirectoryEntryReviewCommentId\" = {1}",
                    cleaned, c.DirectoryEntryReviewCommentId);
            }
        }
    }
    catch
    {
        // Best-effort cleanup — never block startup on it.
    }
}

// MUST be first: applies X-Forwarded-Proto/For/Host before anything else inspects the request.
app.UseForwardedHeaders();

// Exception handling
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            var exceptionHandlerPathFeature = context.Features.Get<IExceptionHandlerPathFeature>();
            var exception = exceptionHandlerPathFeature?.Error;
            if (exception != null)
            {
                var logger = app.Services.GetRequiredService<ILogger<Program>>();
                logger.LogError(exception, StringConstants.GenericExceptionMessage);

                // This terminal handler short-circuits the pipeline, so the request never
                // reaches SecurityHeadersMiddleware. Reuse the same CSP constant so the policy
                // can't drift between the two paths, and 500s aren't served bare.
                var headers = context.Response.Headers;
                headers["Content-Security-Policy"] = SecurityHeadersMiddleware.Csp;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";

                context.Response.StatusCode = 500;

                // Must set an explicit Content-Type. With X-Content-Type-Options: nosniff
                // set above, a body sent with no Content-Type makes WebKit/iOS Safari refuse
                // to render it and offer it as a download instead. text/html renders inline.
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(
                    "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">" +
                    "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                    "<title>Error</title></head><body><p>" +
                    StringConstants.GenericExceptionMessage +
                    "</p></body></html>");
            }
        });
    });
}

// Refuse SQL-injection / script-injection probes in the query string with a bare 400,
// before static files, status-code pages, routing or any controller sees them.
app.UseMiddleware<DirectoryManager.Web.Middleware.SuspiciousInputMiddleware>();

// Site-wide security headers. The no-JS policy (script-src 'none') is identical for
// every response, so this runs early — before static files — and never needs the
// matched endpoint, so it no longer sits after UseRouting.
app.UseSecurityHeaders();

// Checkout, waitlist, invoice and private submission pages never belong in search results
// (the layout also writes a robots meta tag for the static mirror). See NoIndexPaths.
app.Use(async (ctx, next) =>
{
    if (DirectoryManager.Web.Helpers.NoIndexPaths.Matches(ctx.Request.Path.Value))
    {
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers["X-Robots-Tag"] = "noindex";
            return Task.CompletedTask;
        });
    }

    await next();
});

// HTTP -> HTTPS redirect (skips Tor and anything already https via forwarded headers).
app.Use(async (context, next) =>
{
    if (context.Connection.LocalPort == IntegerConstants.DefaultRemoteHttpPort
        && !context.Request.IsHttps
        && !context.Request.Host.Host.EndsWith(StringConstants.TorDomain, StringComparison.OrdinalIgnoreCase))
    {
        var httpsUrl = $"https://{context.Request.Host.Host}{context.Request.Path}{context.Request.QueryString}";
        context.Response.Redirect(httpsUrl, permanent: true);
        return;
    }

    await next();
});

// Swallow client-disconnect noise; log real IO errors instead of hiding them.
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
    {
        // client went away mid-request, nothing to do
    }
    catch (IOException ex)
    {
        ctx.RequestServices.GetRequiredService<ILogger<Program>>()
            .LogDebug(ex, "IO error in request pipeline for {Path}", ctx.Request.Path);
    }
});

// Advertise the .onion mirror via an Onion-Location header (parity with the meta tag).
app.UseMiddleware<OnionLocationMiddleware>();

app.UseResponseCaching();
// Re-execute (not redirect) so a missing page answers with a real 404 status and the error page
// body, at the URL that was asked for. The old redirect turned every 404 into a 302 to
// /errors/404, which answered 200 (a "soft 404" to search engines).
app.UseStatusCodePagesWithReExecute("/errors/{0}");
// Fonts and the dated stylesheets never change in place (a new version gets a new file name),
// so browsers and the CDN may keep them for a year. Without this every refresh re-checked the
// fonts and the text briefly rendered in a fallback font before switching.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var path = ctx.Context.Request.Path;
        if (path.StartsWithSegments("/fonts", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    },
});

// Trim Razor's leftover whitespace (blank lines, trailing spaces, stray CRs) out of rendered
// HTML so every page is a bit smaller. Placed after UseStaticFiles so it only wraps dynamic
// responses, and it never alters <pre>/<textarea>/<script>/<style>.
app.UseMiddleware<DirectoryManager.Web.Middleware.HtmlWhitespaceTrimMiddleware>();

// Apply ETag only to static paths
app.UseWhen(
    ctx =>
       ctx.Request.Path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase) ||
       ctx.Request.Path.StartsWithSegments("/js", StringComparison.OrdinalIgnoreCase) ||
       ctx.Request.Path.StartsWithSegments("/img", StringComparison.OrdinalIgnoreCase) ||
       ctx.Request.Path.StartsWithSegments("/images", StringComparison.OrdinalIgnoreCase) ||
       ctx.Request.Path.StartsWithSegments("/fonts", StringComparison.OrdinalIgnoreCase),
    branch => branch.UseMiddleware<ETagMiddleware>());

// Configure URL rewriting for Production
if (!app.Environment.IsDevelopment())
{
    var rewriteOptions = new RewriteOptions().Add(new RedirectWwwToNonWwwRule());
    app.UseRewriter(rewriteOptions);
}

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// A signed-in (admin) response must never be stored by a CDN or shared cache, whatever the
// pull zone's settings are. Anonymous pages keep their normal headers (the static mirror crawls them).
// Members sign in with their own cookie (path /members), which never sets context.User here, so
// requests carrying it are covered explicitly.
app.Use(async (context, next) =>
{
    if (context.User?.Identity?.IsAuthenticated == true
        || context.Request.Cookies.ContainsKey(DirectoryManager.Web.Constants.MemberAuth.CookieName))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store, private";
            return Task.CompletedTask;
        });
    }

    await next();
});
app.UseSession();
app.MapDefaultControllerRoute();
app.Run();