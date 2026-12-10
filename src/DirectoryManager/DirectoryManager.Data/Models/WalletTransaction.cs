using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using DirectoryManager.Data.Enums;

namespace DirectoryManager.Data.Models
{
    /// <summary>
    /// One row of a Monero GUI wallet history export (CSV), imported by the admin so the
    /// revenue section can show what the wallet actually received. Incoming rows count as
    /// revenue unless marked excluded (for example a transfer from another own wallet).
    /// One row per transaction id, direction and account, so re-importing a newer export
    /// only adds what is new.
    /// </summary>
    public class WalletTransaction
    {
        [Key]
        public int WalletTransactionId { get; set; }

        [Required]
        [MaxLength(64)]
        public string TxId { get; set; } = string.Empty;

        public WalletTxDirection Direction { get; set; }

        /// <summary>Wallet account index (the GUI exports one account at a time).</summary>
        public int SubaddrAccount { get; set; }

        /// <summary>Amount in XMR (atomic units / 10^12).</summary>
        [Column(TypeName = "decimal(24,12)")]
        public decimal AmountXmr { get; set; }

        [Column(TypeName = "decimal(24,12)")]
        public decimal? FeeXmr { get; set; }

        /// <summary>0 while the transaction was still pending at export time.</summary>
        public long BlockHeight { get; set; }

        /// <summary>When the transaction happened (from the export's epoch column), UTC.</summary>
        public DateTime OccurredUtc { get; set; }

        [MaxLength(500)]
        public string? Label { get; set; }

        [MaxLength(64)]
        public string? PaymentId { get; set; }

        [MaxLength(1000)]
        public string? Description { get; set; }

        /// <summary>USD price of 1 XMR used to value this payment (the day it arrived, UTC).</summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal? XmrUsdPrice { get; set; }

        /// <summary>USD value on the day it arrived: AmountXmr x XmrUsdPrice. Null until priced.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? AmountUsd { get; set; }

        /// <summary>Where the price came from: "daily" (MoneroMarketCap history), "nearby day", "spot" or "manual".</summary>
        [MaxLength(20)]
        public string? PriceSource { get; set; }

        /// <summary>True when an incoming payment is not revenue (own transfer, refund ...).</summary>
        public bool ExcludedFromRevenue { get; set; }

        public DateTime ImportedUtc { get; set; }

        [MaxLength(200)]
        public string? ImportFileName { get; set; }
    }
}
