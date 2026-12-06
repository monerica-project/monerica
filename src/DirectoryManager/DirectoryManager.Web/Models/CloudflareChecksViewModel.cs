using DirectoryManager.Data.Enums;

namespace DirectoryManager.Web.Models
{
    public class CloudflareChecksViewModel
    {
        public int UsesCloudflare { get; set; }

        public int NoCloudflare { get; set; }

        public int NotChecked { get; set; }

        public DateTime? LastRunUtc { get; set; }

        /// <summary>"all", "changes" (a listing switched) or "failed" (lookup failed).</summary>
        public string Show { get; set; } = "changes";

        public int Page { get; set; } = 1;

        public int Pages { get; set; } = 1;

        public int Total { get; set; }

        public List<CloudflareCheckRow> Rows { get; set; } = new ();
    }
}
