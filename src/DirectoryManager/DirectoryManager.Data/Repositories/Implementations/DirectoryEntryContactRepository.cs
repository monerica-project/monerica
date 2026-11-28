using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    public sealed class DirectoryEntryContactRepository : IDirectoryEntryContactRepository
    {
        private readonly ApplicationDbContext db;

        public DirectoryEntryContactRepository(ApplicationDbContext db)
        {
            this.db = db;
        }

        public async Task<List<DirectoryEntryContact>> GetByDirectoryEntryIdAsync(int directoryEntryId, CancellationToken ct = default)
        {
            return await this.db.DirectoryEntryContacts
                .AsNoTracking()
                .Where(x => x.DirectoryEntryId == directoryEntryId)
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.DirectoryEntryContactId)
                .ToListAsync(ct);
        }

        public async Task ReplaceAsync(int directoryEntryId, IReadOnlyList<ContactItem> contacts, string userId, CancellationToken ct = default)
        {
            var existing = await this.db.DirectoryEntryContacts
                .Where(x => x.DirectoryEntryId == directoryEntryId)
                .ToListAsync(ct);
            this.db.DirectoryEntryContacts.RemoveRange(existing);

            var now = DateTime.UtcNow;
            int order = 1;
            foreach (var c in contacts)
            {
                this.db.DirectoryEntryContacts.Add(new DirectoryEntryContact
                {
                    DirectoryEntryId = directoryEntryId,
                    SortOrder = order++,
                    ContactType = c.Type,
                    Value = c.Value ?? string.Empty,
                    Label = string.IsNullOrWhiteSpace(c.Label) ? null : c.Label.Trim(),
                    CreatedByUserId = userId,
                    CreateDate = now,
                });
            }

            await this.db.SaveChangesAsync(ct);
        }
    }
}
