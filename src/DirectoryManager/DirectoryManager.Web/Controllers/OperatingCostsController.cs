using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Models.OperatingCosts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace DirectoryManager.Web.Controllers
{
    /// <summary>
    /// Admin-only ledger of what the site costs to run (hosting, advertising, domains ...).
    /// </summary>
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [Route("admin/operating-costs")]
    public class OperatingCostsController : Controller
    {
        private readonly IOperatingCostRepository costs;
        private readonly UserManager<ApplicationUser> userManager;

        public OperatingCostsController(IOperatingCostRepository costs, UserManager<ApplicationUser> userManager)
        {
            this.costs = costs;
            this.userManager = userManager;
        }

        [HttpGet("")]
        public async Task<IActionResult> Index(string? year = null, OperatingCostCategory? category = null)
        {
            var today = DateTime.UtcNow;
            var years = await this.costs.GetYearsAsync();
            if (!years.Contains(today.Year))
            {
                years.Insert(0, today.Year);
            }

            // Default view is the current year; "all" shows everything.
            int? selectedYear = string.Equals(year, "all", StringComparison.OrdinalIgnoreCase)
                ? null
                : (int.TryParse(year, out var y) && y >= 2000 && y <= 2100 ? y : today.Year);

            DateTime? from = selectedYear.HasValue ? new DateTime(selectedYear.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null;
            DateTime? to = from?.AddYears(1);

            if (category.HasValue && !Enum.IsDefined(category.Value))
            {
                category = null;
            }

            var rows = await this.costs.GetAsync(from, to, category);

            return this.View(new OperatingCostListModel
            {
                Costs = rows,
                Summary = OperatingCostMath.Summarize(rows, selectedYear, today),
                Year = selectedYear,
                Category = category,
                Years = years.OrderByDescending(x => x).ToList(),
            });
        }

        [HttpGet("new")]
        public async Task<IActionResult> Create(int? copy = null)
        {
            var form = new OperatingCostFormModel();

            // "Enter again": start from an earlier payment, dated today.
            if (copy.HasValue)
            {
                var source = await this.costs.GetByIdAsync(copy.Value);
                if (source != null)
                {
                    form = ToForm(source);
                    form.OperatingCostId = 0;
                    form.PaidDate = DateTime.UtcNow.Date;
                    form.Reference = null;
                }
            }

            form.KnownVendors = await this.costs.GetVendorsAsync();
            return this.View(form);
        }

        [HttpPost("new")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OperatingCostFormModel form)
        {
            if (!this.ModelState.IsValid)
            {
                form.KnownVendors = await this.costs.GetVendorsAsync();
                return this.View(form);
            }

            var cost = new OperatingCost { CreatedByUserId = this.userManager.GetUserId(this.User) ?? string.Empty };
            Apply(form, cost);
            await this.costs.CreateAsync(cost);

            this.TempData["Message"] = $"Added {cost.UsdAmount:C} to {cost.Vendor}.";
            return this.RedirectToAction(nameof(this.Index), new { year = cost.PaidDate.Year });
        }

        [HttpGet("{id:int}/edit")]
        public async Task<IActionResult> Edit(int id)
        {
            var cost = await this.costs.GetByIdAsync(id);
            if (cost == null)
            {
                return this.NotFound();
            }

            var form = ToForm(cost);
            form.KnownVendors = await this.costs.GetVendorsAsync();
            return this.View(form);
        }

        [HttpPost("{id:int}/edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OperatingCostFormModel form)
        {
            if (!this.ModelState.IsValid)
            {
                form.OperatingCostId = id;
                form.KnownVendors = await this.costs.GetVendorsAsync();
                return this.View(form);
            }

            var cost = new OperatingCost { OperatingCostId = id, UpdatedByUserId = this.userManager.GetUserId(this.User) };
            Apply(form, cost);
            if (!await this.costs.UpdateAsync(cost))
            {
                return this.NotFound();
            }

            this.TempData["Message"] = "Cost updated.";
            return this.RedirectToAction(nameof(this.Index), new { year = cost.PaidDate.Year });
        }

        [HttpGet("{id:int}/delete")]
        public async Task<IActionResult> Delete(int id)
        {
            var cost = await this.costs.GetByIdAsync(id);
            return cost == null ? this.NotFound() : this.View(cost);
        }

        [HttpPost("{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            await this.costs.DeleteAsync(id);
            this.TempData["Message"] = "Cost deleted.";
            return this.RedirectToAction(nameof(this.Index));
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static void Apply(OperatingCostFormModel form, OperatingCost cost)
        {
            // Stored as midnight UTC of the chosen day.
            cost.PaidDate = DateTime.SpecifyKind(form.PaidDate.Date, DateTimeKind.Utc);
            cost.Category = form.Category;
            cost.Vendor = form.Vendor.Trim();
            cost.Description = Clean(form.Description);
            cost.UsdAmount = Math.Round(form.UsdAmount, 2);
            cost.PaidWith = Clean(form.PaidWith);
            cost.Frequency = form.Frequency;
            cost.Reference = Clean(form.Reference);
            cost.Note = Clean(form.Note);
        }

        private static OperatingCostFormModel ToForm(OperatingCost cost) => new ()
        {
            OperatingCostId = cost.OperatingCostId,
            PaidDate = cost.PaidDate,
            Category = cost.Category,
            Vendor = cost.Vendor,
            Description = cost.Description,
            UsdAmount = cost.UsdAmount,
            PaidWith = cost.PaidWith,
            Frequency = cost.Frequency,
            Reference = cost.Reference,
            Note = cost.Note,
        };
    }
}
