using System.ComponentModel;

namespace DirectoryManager.Data.Enums
{
    /// <summary>
    /// Whether the listing's main website is served through Cloudflare (its address resolves to
    /// Cloudflare's network). Set only by the weekly Cloudflare check, never by a form.
    /// <see cref="Unknown"/> (0) is the default and shows nothing on the listing page.
    /// </summary>
    public enum CloudflareUsage
    {
        [Description("Not Checked")]
        Unknown = 0,

        [Description("Yes")]
        Yes = 1,

        [Description("No")]
        No = 2,
    }

    public static class CloudflareUsageExtensions
    {
        /// <summary>The two answers a visitor can filter by.</summary>
        public static readonly IReadOnlyList<CloudflareUsage> Filterable = new[] { CloudflareUsage.Yes, CloudflareUsage.No };

        public static bool IsShown(this CloudflareUsage value) => value == CloudflareUsage.Yes || value == CloudflareUsage.No;

        public static string Explanation(this CloudflareUsage value) => value switch
        {
            CloudflareUsage.Yes => "This website is served through Cloudflare: your connection goes to Cloudflare's network first, which then passes it to the site.",
            CloudflareUsage.No => "This website's address does not point to Cloudflare's network.",
            _ => "Not checked yet.",
        };
    }
}
