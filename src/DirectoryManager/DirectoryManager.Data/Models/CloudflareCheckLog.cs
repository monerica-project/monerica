using System.ComponentModel.DataAnnotations;
using DirectoryManager.Data.Enums;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Models
{
    /// <summary>One run of the Cloudflare check against one listing (kept for a year).</summary>
    [Index(nameof(DirectoryEntryId), nameof(CheckedUtc))]
    [Index(nameof(CheckedUtc))]
    public class CloudflareCheckLog
    {
        public long CloudflareCheckLogId { get; set; }

        public int DirectoryEntryId { get; set; }

        public DateTime CheckedUtc { get; set; }

        /// <summary>The host that was looked up, e.g. "example.com".</summary>
        [MaxLength(255)]
        public string Host { get; set; } = string.Empty;

        /// <summary>What the listing showed before this check.</summary>
        public CloudflareUsage Previous { get; set; }

        /// <summary>What this check found. <see cref="CloudflareUsage.Unknown"/> = the lookup failed and nothing was changed.</summary>
        public CloudflareUsage Result { get; set; }

        /// <summary>True when the listing's shown answer changed (first answer or a switch).</summary>
        public bool Changed { get; set; }

        /// <summary>Why: the addresses found, or the lookup error.</summary>
        [MaxLength(400)]
        public string? Evidence { get; set; }
    }
}
