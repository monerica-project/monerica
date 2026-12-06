using DirectoryManager.Data.Models;
using DirectoryManager.DisplayFormatting.Enums;
using DirectoryManager.DisplayFormatting.Models;
using DirectoryManager.Utilities.Helpers;

namespace DirectoryManager.DisplayFormatting.Helpers
{
    public static class ViewModelConverter
    {
        public static List<DirectoryEntryViewModel> ConvertToViewModels(
                List<DirectoryEntry> directoryEntries,
                DateDisplayOption option = DateDisplayOption.NotDisplayed,
                ItemDisplayType itemDisplayType = ItemDisplayType.Normal,
                string link2Name = "",
                string link3Name = "")
        {
            return directoryEntries.Select(entry => new DirectoryEntryViewModel
            {
                ItemPath = UrlBuilder.ListingPath(entry.DirectoryEntryKey),
                DateOption = option,
                IsSponsored = false,
                Link2Name = link2Name,
                Link3Name = link3Name,
                Link = entry.Link,
                Name = entry.Name,
                DirectoryEntryKey = entry.DirectoryEntryKey,
                Description = entry.Description,
                DirectoryEntryId = entry.DirectoryEntryId,
                DirectoryStatus = entry.DirectoryStatus,
                KycPolicy = entry.KycPolicy,
                Link2 = entry.Link2,
                Link3 = entry.Link3,
                StreetAddress = entry.StreetAddress,
                City = entry.City,
                StateRegion = entry.StateRegion,
                PostalCode = entry.PostalCode,
                Note = entry.Note,
                Processor = entry.Processor,
                SubCategoryId = entry.SubCategoryId,
                SubCategory = entry.SubCategory,
                CreateDate = entry.CreateDate,
                UpdateDate = entry.UpdateDate,
                LinkA = entry.LinkA,
                Link2A = entry.Link2A,
                Link3A = entry.Link3A,
                Liquidity = entry.Liquidity,
                RateType = entry.RateType,
                SiteJavaScript = entry.SiteJavaScript,
                Cloudflare = entry.Cloudflare,
                CloudflareCheckedUtc = entry.CloudflareCheckedUtc,
                RestrictedCountries = entry.RestrictedCountries,
                VpnPolicy = entry.VpnPolicy,
                TorPolicy = entry.TorPolicy,
                OtherRestrictions = entry.OtherRestrictions,
                DirectoryBadge = entry.DirectoryBadge,
                ItemDisplayType = itemDisplayType,
                CountryCode = entry.CountryCode,
                PgpKey = entry.PgpKey,
                FoundedDate = entry.FoundedDate
            }).ToList();
        }
    }
}