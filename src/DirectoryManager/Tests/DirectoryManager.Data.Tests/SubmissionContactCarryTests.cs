using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Tests
{
    public class SubmissionContactCarryTests
    {
        [Fact]
        public async Task AutomatedEdit_KeepsEveryContactOfTheListing()
        {
            using var db = NewDb();
            db.DirectoryEntryContacts.Add(Row(1, ContactType.Discord, "https://discord.gg/shop"));
            db.DirectoryEntryContacts.Add(Row(2, ContactType.Telegram, "https://t.me/shop"));
            await db.SaveChangesAsync();

            // Only the email is in the old columns, as on the listings that lost contacts.
            var saved = await new SubmissionRepository(db).CreateAsync(new Submission { Name = "Shop", Link = "https://shop.example", DirectoryEntryId = 7, Email = "a@shop.example" });

            Assert.Equal(
                new[] { ContactType.Email, ContactType.Discord, ContactType.Telegram },
                saved.Contacts.Select(c => c.Type));
        }

        [Fact]
        public async Task ContactsRemovedOnPurpose_AndNewListings_AreLeftAlone()
        {
            using var db = NewDb();
            db.DirectoryEntryContacts.Add(Row(1, ContactType.Discord, "https://discord.gg/shop"));
            await db.SaveChangesAsync();
            var repo = new SubmissionRepository(db);

            var removed = await repo.CreateAsync(new Submission { Name = "Shop", Link = "https://shop.example", DirectoryEntryId = 7, Contacts = new List<ContactItem>() });
            var isNew = await repo.CreateAsync(new Submission { Name = "New", Link = "https://new.example" });

            Assert.Equal("[]", removed.ContactsJson);
            Assert.Null(isNew.ContactsJson);
        }

        private static DirectoryEntryContact Row(int order, ContactType type, string value) =>
            new() { DirectoryEntryId = 7, SortOrder = order, ContactType = type, Value = value, CreatedByUserId = "t" };

        private static ApplicationDbContext NewDb() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"contact-carry-{Guid.NewGuid()}").Options);
    }
}
