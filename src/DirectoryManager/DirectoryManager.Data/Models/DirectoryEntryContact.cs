using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.BaseModels;

namespace DirectoryManager.Data.Models
{
    /// <summary>One contact method of a listing (Telegram, SimpleX, a support page, ...).</summary>
    public sealed class DirectoryEntryContact : UserStateInfo
    {
        public const int MaxValueLength = 500;
        public const int MaxLabelLength = 60;

        [Key]
        public int DirectoryEntryContactId { get; set; }

        [Required]
        public int DirectoryEntryId { get; set; }

        /// <summary>Display order, starting at 1.</summary>
        public int SortOrder { get; set; } = 1;

        public ContactType ContactType { get; set; }

        /// <summary>The address, handle or link, already cleaned by ContactMethodHelper.</summary>
        [Required]
        [MaxLength(MaxValueLength)]
        public string Value { get; set; } = string.Empty;

        /// <summary>Optional short note shown next to it, such as "Sales" or "Support".</summary>
        [MaxLength(MaxLabelLength)]
        public string? Label { get; set; }

        [ForeignKey(nameof(DirectoryEntryId))]
        public DirectoryEntry? DirectoryEntry { get; set; }
    }
}
