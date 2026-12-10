namespace DirectoryManager.Web.Models
{
    /// <summary>A category or subcategory page where a listing is showing as the Featured pick.</summary>
    /// <param name="Name">The category or subcategory name.</param>
    /// <param name="Path">The page path, for example "/web-hosting/dedicated-servers".</param>
    public record FeaturedSpot(string Name, string Path);
}
