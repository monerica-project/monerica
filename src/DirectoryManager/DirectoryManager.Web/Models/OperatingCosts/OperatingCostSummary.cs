using System.ComponentModel.DataAnnotations;
using System.Reflection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Models.OperatingCosts
{
    public class OperatingCostSummary
    {
        public decimal Total { get; set; }

        public int Count { get; set; }

        /// <summary>Total divided by the calendar months the period covers so far.</summary>
        public decimal AveragePerMonth { get; set; }

        public List<(OperatingCostCategory Category, decimal Total, int Count)> ByCategory { get; set; } = new ();

        /// <summary>One row per calendar month, newest first, with that month's split by category.</summary>
        public List<OperatingCostMonth> ByMonth { get; set; } = new ();

        public List<(string Vendor, decimal Total, int Count)> ByVendor { get; set; } = new ();

        /// <summary>What the recurring payments in the period add up to per month (yearly / 12, quarterly / 3).</summary>
        public decimal RecurringPerMonth { get; set; }
    }
}
