using DirectoryManager.Data.Models;

namespace DirectoryManager.Data.Repositories.Interfaces
{
    public interface IDirectoryEntryContactRepository
    {
        Task<List<DirectoryEntryContact>> GetByDirectoryEntryIdAsync(int directoryEntryId, CancellationToken ct = default);

        /// <summary>Replaces the listing's whole contact list with the given (already cleaned) one.</summary>
        Task ReplaceAsync(int directoryEntryId, IReadOnlyList<ContactItem> contacts, string userId, CancellationToken ct = default);
    }
}
