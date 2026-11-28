using DirectoryManager.Data.Enums;

namespace DirectoryManager.Data.Models
{
    /// <summary>
    /// A contact method as the forms bind it. Value and Label are nullable so that the blank rows
    /// of a form bind cleanly; blank rows are dropped when the list is cleaned.
    /// </summary>
    public sealed class ContactItem
    {
        public ContactType Type { get; set; }

        public string? Value { get; set; }

        public string? Label { get; set; }
    }
}
