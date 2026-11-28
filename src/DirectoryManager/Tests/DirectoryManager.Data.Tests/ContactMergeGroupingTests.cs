using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using Xunit;

namespace DirectoryManager.Data.Tests
{
    public class ContactMergeGroupingTests
    {
        [Fact]
        public void SamePlatform_IsListedTogether_InFirstAppearanceOrder()
        {
            var rows = new[]
            {
                new ContactItem { Type = ContactType.Telegram, Value = "https://t.me/shop" },
                new ContactItem { Type = ContactType.SimpleX, Value = "https://smp8.simplex.im/a#abc" },
                new ContactItem { Type = ContactType.Telegram, Value = "https://t.me/shop_support" },
                new ContactItem { Type = ContactType.X, Value = "https://x.com/shop" },
                new ContactItem { Type = ContactType.SimpleX, Value = "https://smp9.simplex.im/a#def" },
            };

            var shown = ContactMethodHelper.Merge(rows, null, null).Select(c => c.Type).ToList();

            Assert.Equal(
                new[] { ContactType.Telegram, ContactType.Telegram, ContactType.SimpleX, ContactType.SimpleX, ContactType.X },
                shown);
        }
    }
}
