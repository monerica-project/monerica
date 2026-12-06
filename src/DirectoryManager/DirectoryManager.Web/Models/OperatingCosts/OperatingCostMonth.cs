using System.ComponentModel.DataAnnotations;
using System.Reflection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Models.OperatingCosts
{
    public class OperatingCostMonth
    {
        public int Year { get; set; }

        public int Month { get; set; }

        public decimal Total { get; set; }

        public Dictionary<OperatingCostCategory, decimal> ByCategory { get; set; } = new ();
    }
}
