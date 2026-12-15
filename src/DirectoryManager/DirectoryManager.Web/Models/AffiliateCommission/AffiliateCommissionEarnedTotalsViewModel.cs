using System.ComponentModel.DataAnnotations;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.TransferModels;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace DirectoryManager.Web.Models.AffiliateCommissionPaid
{
    public class AffiliateCommissionEarnedTotalsViewModel
    {
        public List<AffiliateCommissionEarnedTotal> Totals { get; set; } = new();

        // The chosen reporting period (same keys as /admin/revenue).
        public string Period { get; set; } = "all";

        public string PeriodLabel { get; set; } = string.Empty;

        public IReadOnlyList<(string Key, string Label)> PeriodOptions { get; set; } = Array.Empty<(string, string)>();

        // First and last day of the period (inclusive); both null for "All time".
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public decimal GrandTotalUsd { get; set; }
    }
}