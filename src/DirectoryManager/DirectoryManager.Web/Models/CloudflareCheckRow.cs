using DirectoryManager.Data.Enums;

namespace DirectoryManager.Web.Models
{
    public class CloudflareCheckRow
    {
        public DateTime CheckedUtc { get; set; }

        public int DirectoryEntryId { get; set; }

        public string Name { get; set; } = string.Empty;

        public string? ProfilePath { get; set; }

        public string Host { get; set; } = string.Empty;

        public CloudflareUsage Previous { get; set; }

        public CloudflareUsage Result { get; set; }

        public bool Changed { get; set; }

        public string? Evidence { get; set; }
    }
}
