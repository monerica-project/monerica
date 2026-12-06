using System.ComponentModel.DataAnnotations;
using System.Reflection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Models.OperatingCosts
{
    public class OperatingCostListModel
    {
        public List<OperatingCost> Costs { get; set; } = new ();

        public OperatingCostSummary Summary { get; set; } = new ();

        /// <summary>Selected year; null means all time.</summary>
        public int? Year { get; set; }

        public OperatingCostCategory? Category { get; set; }

        public List<int> Years { get; set; } = new ();
    }
}
