using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.NewsletterWatcher.Watch;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Monerica newsletter watcher. Every few hours (systemd timer) it reads The Monero Moon's feed.
// When there is a new issue, the AI picks out projects that could be listed and each one that is
// not already known becomes a pending submission. It never publishes: the submission reviewer
// drafts the details and the owner approves on /admin/submission-review.
// By hand: --dry-run (print only) and --issue issue-93 (read one issue again, old ones too).
Console.WriteLine($"NewsletterWatcher starting {DateTime.UtcNow:u}");

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

var config = new ConfigurationBuilder()
    .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .Build();

var options = config.GetSection("NewsletterWatcher").Get<NewsletterOptions>() ?? new NewsletterOptions();
options.ApiKey = config["Anthropic:ApiKey"] ?? string.Empty;
options.BaseUrl = config["Anthropic:BaseUrl"] ?? options.BaseUrl;
options.DryRun |= args.Contains("--dry-run");
var issueArg = Array.IndexOf(args, "--issue");
if (issueArg >= 0 && issueArg + 1 < args.Length)
{
    options.OnlyIssue = args[issueArg + 1];
}

if (string.IsNullOrWhiteSpace(options.ApiKey))
{
    Console.WriteLine("Anthropic:ApiKey is not set: nothing to do.");
    return 1;
}

var services = new ServiceCollection()
    .AddDbContext<ApplicationDbContext>(o => DbProvider.Configure(o, config))
    .AddSingleton(options)
    .AddSingleton<INewsletterFeed>(_ => new NewsletterFeed(new HttpClient(), options))
    .AddSingleton<IClaudeIssueService>(_ => new ClaudeIssueService(new HttpClient(), options))
    .AddScoped<NewsletterRunner>()
    .BuildServiceProvider();

using var scope = services.CreateScope();
using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(18));
var t = await scope.ServiceProvider.GetRequiredService<NewsletterRunner>().RunAsync(cts.Token);
Console.WriteLine($"NewsletterWatcher finished: {t.Issues} new issue(s), {t.Submitted} submitted, {t.Skipped} skipped.");
return t.Failed ? 1 : 0;
