using System.ComponentModel.DataAnnotations;

namespace DirectoryManager.Data.Enums
{
    /// <summary>
    /// What a running cost of the site was spent on. Values are stored, so never renumber them.
    /// </summary>
    public enum OperatingCostCategory
    {
        [Display(Name = "Hosting & servers")]
        Hosting = 1,

        [Display(Name = "Domains & DNS")]
        Domains = 2,

        [Display(Name = "Advertising & promotion")]
        Advertising = 3,

        [Display(Name = "Software & subscriptions")]
        Software = 4,

        [Display(Name = "Contractors & freelancers")]
        Contractors = 5,

        [Display(Name = "Content & video production")]
        Content = 6,

        [Display(Name = "Payment & network fees")]
        PaymentFees = 7,

        [Display(Name = "Legal & accounting")]
        Professional = 8,

        [Display(Name = "Test purchases & reviews")]
        TestPurchases = 9,

        [Display(Name = "Other")]
        Other = 99,
    }
}
