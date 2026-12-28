using DirectoryManager.Data.Enums;
using DirectoryManager.Web.Activity;

namespace DirectoryManager.Web.Models.Reports
{
    public class ProcessingTimeReportViewModel
    {
        public string Period { get; set; } = string.Empty;

        public string PeriodLabel { get; set; } = string.Empty;

        public DateTime From { get; set; }

        /// <summary>Gets or sets the exclusive end of the range (UTC).</summary>
        public DateTime To { get; set; }

        public IReadOnlyList<(string Key, string Label)> PeriodOptions { get; set; } = Array.Empty<(string, string)>();

        public ProcessingTimeStats Overall { get; set; } = null!;

        public Dictionary<SiteActivityType, ProcessingTimeStats> ByType { get; set; } = new();

        public List<(DateTime MonthStart, ProcessingTimeStats Stats)> ByMonth { get; set; } = new();
    }
}
