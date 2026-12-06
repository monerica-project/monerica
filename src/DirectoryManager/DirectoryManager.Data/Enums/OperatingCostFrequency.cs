using System.ComponentModel.DataAnnotations;

namespace DirectoryManager.Data.Enums
{
    /// <summary>
    /// How often a cost comes back. A label on the payment only: each payment is still entered once.
    /// </summary>
    public enum OperatingCostFrequency
    {
        [Display(Name = "One time")]
        OneTime = 0,

        [Display(Name = "Monthly")]
        Monthly = 1,

        [Display(Name = "Quarterly")]
        Quarterly = 2,

        [Display(Name = "Yearly")]
        Yearly = 3,
    }
}
