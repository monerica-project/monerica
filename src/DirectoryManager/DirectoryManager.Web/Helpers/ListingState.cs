using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Web.Helpers
{
    /// <summary>A listing's state at a point in time.</summary>
    public sealed record ListingState(int EntryId, DirectoryStatus Status, string? CountryCode, int? SubCategoryId);
}
