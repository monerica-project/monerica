using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.BaseModels;

namespace DirectoryManager.Data.Models
{
    /// <summary>
    /// One payment made to keep the site running (hosting, advertising, domains and so on).
    /// Entered by hand in the admin area; nothing public reads it.
    /// </summary>
    public class OperatingCost : UserStateInfo
    {
        [Key]
        public int OperatingCostId { get; set; }

        /// <summary>The day the payment was made (UTC date).</summary>
        [Required]
        public DateTime PaidDate { get; set; }

        [Required]
        public OperatingCostCategory Category { get; set; }

        /// <summary>Who was paid, e.g. the hosting company.</summary>
        [Required]
        [MaxLength(150)]
        public string Vendor { get; set; } = string.Empty;

        /// <summary>What it was for.</summary>
        [MaxLength(300)]
        public string? Description { get; set; }

        /// <summary>Cost in US dollars on the day it was paid.</summary>
        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal UsdAmount { get; set; }

        /// <summary>What it was paid with (free text: XMR, BTC, card ...).</summary>
        [MaxLength(40)]
        public string? PaidWith { get; set; }

        public OperatingCostFrequency Frequency { get; set; }

        /// <summary>Invoice number, transaction id or link to a receipt.</summary>
        [MaxLength(300)]
        public string? Reference { get; set; }

        [MaxLength(1000)]
        public string? Note { get; set; }
    }
}
