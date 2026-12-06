using System.ComponentModel.DataAnnotations;
using System.Reflection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Models.OperatingCosts
{
    public class OperatingCostFormModel
    {
        public int OperatingCostId { get; set; }

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Date paid")]
        public DateTime PaidDate { get; set; } = DateTime.UtcNow.Date;

        [Required]
        [Display(Name = "Category")]
        public OperatingCostCategory Category { get; set; } = OperatingCostCategory.Hosting;

        [Required]
        [MaxLength(150)]
        [Display(Name = "Paid to")]
        public string Vendor { get; set; } = string.Empty;

        [MaxLength(300)]
        [Display(Name = "What for")]
        public string? Description { get; set; }

        [Required]
        [Range(0.01, 10000000, ErrorMessage = "Enter the amount in US dollars.")]
        [Display(Name = "Amount (USD)")]
        public decimal UsdAmount { get; set; }

        [MaxLength(40)]
        [Display(Name = "Paid with")]
        public string? PaidWith { get; set; }

        [Display(Name = "How often")]
        public OperatingCostFrequency Frequency { get; set; }

        [MaxLength(300)]
        [Display(Name = "Invoice / transaction reference")]
        public string? Reference { get; set; }

        [MaxLength(1000)]
        public string? Note { get; set; }

        /// <summary>Vendors used before, offered as suggestions.</summary>
        public List<string> KnownVendors { get; set; } = new ();
    }
}
