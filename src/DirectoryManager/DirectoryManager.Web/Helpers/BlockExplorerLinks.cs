using System.Text.RegularExpressions;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>
    /// Recognizes links to blockchain explorers. A transaction or a wallet balance only shows that
    /// coins exist or moved, not who owns them or that a third party holds them, so it cannot be
    /// the proof of a deposit guarantee.
    /// </summary>
    public static class BlockExplorerLinks
    {
        private static readonly string[] KnownHosts =
        {
            "xmrchain.net",
            "moneroblocks.info",
            "monerohash.com",
            "exploremonero.com",
            "moneroexplorer.org",
            "xmrscan.org",
            "mempool.space",
            "blockstream.info",
            "blockchain.com",
            "blockchain.info",
            "btc.com",
            "blockchair.com",
            "blockcypher.com",
            "tokenview.io",
            "oklink.com",
            "bitinfocharts.com",
            "btcscan.org",
            "blockonomics.co",
            "chainz.cryptoid.info",
            "1ml.com",
            "amboss.space",
            "etherscan.io",
            "bscscan.com",
            "polygonscan.com",
            "arbiscan.io",
            "basescan.org",
            "snowtrace.io",
            "ftmscan.com",
            "tronscan.org",
            "tronscan.io",
            "solscan.io",
            "tonscan.org",
            "tonviewer.com",
            "suiscan.xyz",
            "xrpscan.com",
            "bithomp.com",
            "cardanoscan.io",
            "dogechain.info",
            "ethplorer.io",
            "blockscout.com",
            "debank.com",
            "arkhamintelligence.com",
            "arkm.com",
        };

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

        // explorer.example.com, blockexplorer.example.com, example-explorer.com, etherscan-style subdomains.
        private static readonly Regex ExplorerHost = new(
            @"(^|[.-])(block-?chain-?|block-?|tx-?)?explorer([.-]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

        // /tx/<id>, /address/<id>, #/transaction/<id>, ?txid=<id>: covers explorers that are not in the list.
        private static readonly Regex ExplorerPath = new(
            @"[/?&#](tx|txs|txid|tx_hash|txhash|transaction|transactions|address|addr|wallet)[/=](0x)?[a-z0-9]{20,}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

        // A bare transaction or block hash (64 hex characters) anywhere after the host.
        private static readonly Regex Hash = new(
            @"(?<![a-z0-9])(0x)?[0-9a-f]{64}(?![a-z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

        public static bool IsMatch(string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            {
                return false;
            }

            var host = uri.Host.TrimEnd('.');
            if (KnownHosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            var rest = Uri.UnescapeDataString(uri.PathAndQuery + uri.Fragment);
            return ExplorerHost.IsMatch(host) || ExplorerPath.IsMatch(rest) || Hash.IsMatch(rest);
        }
    }
}
