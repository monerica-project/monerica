using System.Net;
using System.Net.Sockets;

namespace DirectoryManager.Data.Helpers
{
    /// <summary>
    /// Cloudflare's published address ranges (https://www.cloudflare.com/ips/) and the test for
    /// "is this address inside them". A website proxied by Cloudflare always resolves to these.
    /// </summary>
    public sealed class CloudflareNetwork
    {
        /// <summary>The ranges as published on 2026-12-05; used when the live list cannot be fetched.</summary>
        public static readonly IReadOnlyList<string> BuiltInRanges = new[]
        {
            "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18",
            "108.162.192.0/18", "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17",
            "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
            "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32",
            "2a06:98c0::/29", "2c0f:f248::/32",
        };

        private readonly List<(byte[] Prefix, int Bits)> ranges;

        private CloudflareNetwork(List<(byte[] Prefix, int Bits)> ranges)
        {
            this.ranges = ranges;
        }

        public int RangeCount => this.ranges.Count;

        public static CloudflareNetwork BuiltIn() => Parse(BuiltInRanges)!;

        /// <summary>Builds the range list from CIDR lines; null when any line is not a valid range or the list is implausibly short.</summary>
        public static CloudflareNetwork? Parse(IEnumerable<string> cidrLines)
        {
            var parsed = new List<(byte[] Prefix, int Bits)>();
            foreach (var raw in cidrLines)
            {
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var parts = line.Split('/');
                if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var ip) || !int.TryParse(parts[1], out var bits))
                {
                    return null;
                }

                var bytes = ip.GetAddressBytes();
                int minBits = ip.AddressFamily == AddressFamily.InterNetwork ? 8 : 16;
                if (bits < minBits || bits > bytes.Length * 8)
                {
                    return null;
                }

                parsed.Add((bytes, bits));
            }

            return parsed.Count >= 10 ? new CloudflareNetwork(parsed) : null;
        }

        public bool Contains(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            var bytes = address.GetAddressBytes();
            foreach (var (prefix, bits) in this.ranges)
            {
                if (prefix.Length != bytes.Length)
                {
                    continue;
                }

                int whole = bits / 8, rest = bits % 8;
                bool match = true;
                for (int i = 0; i < whole && match; i++)
                {
                    match = prefix[i] == bytes[i];
                }

                if (match && rest > 0)
                {
                    int mask = (0xFF << (8 - rest)) & 0xFF;
                    match = (prefix[whole] & mask) == (bytes[whole] & mask);
                }

                if (match)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The host to look up for a listing link, or null when the link has no public DNS name
        /// (onion, I2P, a bare IP address or something that is not a web address).
        /// </summary>
        public static string? PublicHost(string? link)
        {
            if (string.IsNullOrWhiteSpace(link) || !Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }

            var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
            if (host.Length == 0 || !host.Contains('.') || host.EndsWith(".onion", StringComparison.Ordinal)
                || host.EndsWith(".i2p", StringComparison.Ordinal) || IPAddress.TryParse(host, out _))
            {
                return null;
            }

            return host;
        }
    }
}
