namespace DirectoryManager.CloudflareChecker
{
    public class CloudflareCheckerOptions
    {
        public string RangesV4Url { get; set; } = "https://www.cloudflare.com/ips-v4";

        public string RangesV6Url { get; set; } = "https://www.cloudflare.com/ips-v6";

        public int Concurrency { get; set; } = 8;

        public int LookupTimeoutSeconds { get; set; } = 10;

        /// <summary>If more than this share of lookups fail, DNS on this server is broken: change nothing.</summary>
        public double MaxFailedShare { get; set; } = 0.3;

        /// <summary>If more than this share of already-known listings would switch in one run, something is wrong: change nothing.</summary>
        public double MaxSwitchedShare { get; set; } = 0.15;

        /// <summary>How often a listing that has an answer is looked up again.</summary>
        public int RecheckDays { get; set; } = 7;

        /// <summary>How long to wait before retrying a listing whose lookup failed and that has no answer yet.</summary>
        public int RetryFailedHours { get; set; } = 24;

        public int LogRetentionDays { get; set; } = 365;
    }
}
