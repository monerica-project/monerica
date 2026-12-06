using System.Net;
using DirectoryManager.CloudflareChecker;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Helpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// Monerica Cloudflare check. Runs every hour (systemd timer) and looks up the listings that are due:
// new ones straight away, every other one once a week. It looks up the listing's main website
// and records whether its address is on Cloudflare's network. DNS only, so no listed site is contacted.
Console.WriteLine($"CloudflareChecker starting {DateTime.UtcNow:u}");

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

var config = new ConfigurationBuilder()
    .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .Build();

var options = config.GetSection("CloudflareChecker").Get<CloudflareCheckerOptions>() ?? new CloudflareCheckerOptions();

// Cloudflare publishes its address ranges; use the live list when it can be fetched and looks right.
var network = CloudflareNetwork.BuiltIn();
try
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 200_000 };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("MonericaBot/1.0 (+https://monerica.com)");
    var v4 = await http.GetStringAsync(options.RangesV4Url);
    var v6 = await http.GetStringAsync(options.RangesV6Url);
    var live = CloudflareNetwork.Parse((v4 + "\n" + v6).Split('\n'));
    if (live != null)
    {
        network = live;
        Console.WriteLine($"Using Cloudflare's published list: {network.RangeCount} ranges.");
    }
    else
    {
        Console.WriteLine($"The published list did not parse; using the built-in {network.RangeCount} ranges.");
    }
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
{
    Console.WriteLine($"Could not fetch the published list ({ex.Message}); using the built-in {network.RangeCount} ranges.");
}

var services = new ServiceCollection()
    .AddDbContext<ApplicationDbContext>(o => DbProvider.Configure(o, config))
    .BuildServiceProvider();
using var scope = services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

var outcome = await CloudflareCheckRun.RunAsync(
    db, network, options, (host, ct) => Dns.GetHostAddressesAsync(host, ct), DateTime.UtcNow, CancellationToken.None);

if (outcome.Aborted != null)
{
    Console.Error.WriteLine("Nothing was changed: " + outcome.Aborted + ".");
    return 1;
}

if (outcome.Checked == 0)
{
    Console.WriteLine("CloudflareChecker finished: no listing is due.");
    return 0;
}

Console.WriteLine($"CloudflareChecker finished: {outcome.Checked} hosts looked up, {outcome.Yes} on Cloudflare, {outcome.No} not, " +
    $"{outcome.Failed} failed; {outcome.FirstAnswers} first answers, {outcome.Switched} switched.");
return 0;
