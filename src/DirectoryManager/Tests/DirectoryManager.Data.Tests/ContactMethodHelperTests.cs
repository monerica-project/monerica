using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Data.Tests
{
    public class ContactMethodHelperTests
    {
        [Theory]
        [InlineData(ContactType.Email, "mailto:Support@Example.com", "Support@Example.com", "mailto:Support@Example.com")]
        [InlineData(ContactType.Telegram, "@PabloExch", "https://t.me/PabloExch", "https://t.me/PabloExch")]
        [InlineData(ContactType.Telegram, "https://t.me/waldenpay_com/", "https://t.me/waldenpay_com", "https://t.me/waldenpay_com")]
        [InlineData(ContactType.X, "@waldenpay", "https://x.com/waldenpay", "https://x.com/waldenpay")]
        [InlineData(ContactType.X, "https://twitter.com/monerica?s=20", "https://x.com/monerica", "https://x.com/monerica")]
        [InlineData(ContactType.SimpleX, "https://smp15.simplex.im/a#Ur4hY_MTA6S", "https://smp15.simplex.im/a#Ur4hY_MTA6S", "https://smp15.simplex.im/a#Ur4hY_MTA6S")]
        [InlineData(ContactType.Discord, "https://xmr.cards/support", "https://xmr.cards/support", "https://xmr.cards/support")]
        [InlineData(ContactType.Matrix, "@admin:matrix.org", "@admin:matrix.org", "https://matrix.to/#/%40admin%3Amatrix.org")]
        [InlineData(ContactType.Xmpp, "xmpp:shop@jabber.org", "shop@jabber.org", "xmpp:shop@jabber.org")]
        [InlineData(ContactType.Phone, "+1 (555) 123-4567", "+1 (555) 123-4567", "tel:+15551234567")]
        [InlineData(ContactType.WhatsApp, "+44 20 7946 0958", "+44 20 7946 0958", "https://wa.me/442079460958")]
        [InlineData(ContactType.Signal, "shop.42", "shop.42", null)]
        [InlineData(ContactType.Other, "Briar: find us at the meetup", "Briar: find us at the meetup", null)]
        public void GoodValues_AreCleaned_AndLinkWhereTheyCan(ContactType type, string raw, string cleaned, string? href)
        {
            Assert.True(ContactMethodHelper.TryNormalize(type, raw, out var value, out var error), error);
            Assert.Equal(cleaned, value);
            Assert.Equal(href, ContactMethodHelper.Href(type, value));
        }

        [Theory]
        [InlineData(ContactType.Email, "not an email")]
        [InlineData(ContactType.Telegram, "has spaces in it")]
        [InlineData(ContactType.Discord, "xmr.cards/support")]
        [InlineData(ContactType.Discord, "javascript:alert(1)")]
        [InlineData(ContactType.Other, "javascript://x.com/%0aalert(1)")]
        [InlineData(ContactType.Other, "<script>alert(1)</script>")]
        [InlineData(ContactType.Session, "05abc")]
        [InlineData(ContactType.Phone, "call me")]
        [InlineData(ContactType.Unknown, "something")]
        [InlineData(ContactType.Telegram, "")]
        public void BadValues_AreRefusedWithAReason(ContactType type, string raw)
        {
            Assert.False(ContactMethodHelper.TryNormalize(type, raw, out _, out var error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void Href_IsNeverAScriptOrDataAddress()
        {
            foreach (var type in ContactMethodHelper.Selectable)
            {
                foreach (var v in new[] { "javascript:alert(1)", "data:text/html,x", "vbscript:x", "file:///etc/passwd" })
                {
                    Assert.Null(ContactMethodHelper.Href(type, v));
                }
            }
        }

        [Fact]
        public void Session_IdIsAccepted_AndShownAsText()
        {
            var id = "05" + new string('a', 64);
            Assert.True(ContactMethodHelper.TryNormalize(ContactType.Session, id.ToUpperInvariant(), out var value, out _));
            Assert.Equal(id, value);
            Assert.Null(ContactMethodHelper.Href(ContactType.Session, value));
        }

        [Fact]
        public void Clean_DropsBlankRowsAndDuplicates_ReportsBadRows_AndCapsTheList()
        {
            var rows = new List<ContactItem>
            {
                new () { Type = ContactType.Telegram, Value = "@shop", Label = " Support " },
                new () { Type = ContactType.Email, Value = "  " },
                new () { Type = ContactType.Telegram, Value = "https://t.me/shop" },
                new () { Type = ContactType.Email, Value = "nope" },
                new () { Type = ContactType.Discord, Value = "https://shop.example/help" },
            };
            var cleaned = ContactMethodHelper.Clean(rows, out var problems);

            Assert.Equal(2, cleaned.Count);
            Assert.Equal("https://t.me/shop", cleaned[0].Value);
            Assert.Equal("Support", cleaned[0].Label);
            Assert.Equal(ContactType.Discord, cleaned[1].Type);
            var problem = Assert.Single(problems);
            Assert.Equal(3, problem.Row);

            var many = Enumerable.Range(0, 20).Select(i => new ContactItem { Type = ContactType.Discord, Value = $"https://shop.example/help/{i}" });
            Assert.Equal(ContactMethodHelper.MaxContacts, ContactMethodHelper.Clean(many, out _).Count);
        }

        [Fact]
        public void EveryKindHasANameAndAHint()
        {
            foreach (var type in ContactMethodHelper.Selectable)
            {
                Assert.False(string.IsNullOrWhiteSpace(ContactMethodHelper.Label(type)));
                Assert.False(string.IsNullOrWhiteSpace(ContactMethodHelper.Placeholder(type)));
            }

            Assert.Equal("SimpleX", ContactMethodHelper.Label(ContactType.SimpleX));
            Assert.DoesNotContain(ContactType.SupportPage, ContactMethodHelper.Selectable);
        }
    
        [Fact]
        public void OldMessengerAndSocial_ShowUnderPlatformNames_AndNeverTwice()
        {
            var rows = new List<ContactItem>
            {
                new () { Type = ContactType.Telegram, Value = "https://t.me/xmr_cards" },
                new () { Type = ContactType.SupportPage, Value = "https://xmr.cards/support" },
            };
            var shown = ContactMethodHelper.Merge(rows, "https://t.me/xmr_cards/ https://smp8.simplex.im/a#PXXkfyKUThgESK8BWN97sRpuk4j9N10s6rbIuUjD1ag", "@xmrcards, https://www.instagram.com/xmrcards/");

            Assert.Equal(
                new[] { "Telegram", "SimpleX", "X", "Instagram" },
                shown.Select(ContactMethodHelper.Heading));
            Assert.Equal("https://x.com/xmrcards", shown[2].Value);
            Assert.DoesNotContain(shown, c => c.Type == ContactType.SupportPage);
        }

        [Fact]
        public void OldFields_BareHandleIsTelegramInMessenger_AndJunkIsDropped()
        {
            var found = ContactMethodHelper.FromLegacy("@shop_support javascript:alert(1) <b>", null);
            var only = Assert.Single(found);
            Assert.Equal(ContactType.Telegram, only.Type);
            Assert.Equal("https://t.me/shop_support", only.Value);
        }

        [Fact]
        public void ContactList_IsCopiedIntoTheOldColumns_AndEmailJoinsTheOneList()
        {
            var rows = new List<ContactItem>
            {
                new () { Type = ContactType.Email, Value = "support@shop.example" },
                new () { Type = ContactType.Telegram, Value = "https://t.me/shop" },
                new () { Type = ContactType.SimpleX, Value = "https://smp8.simplex.im/a#PXXkfyKUThgESK8BWN97sRpuk4j9N10s6rbIuUjD1ag" },
                new () { Type = ContactType.X, Value = "https://x.com/shop" },
            };
            var (email, messenger, social) = ContactMethodHelper.Mirror(rows);
            Assert.Equal("support@shop.example", email);
            Assert.Equal("https://t.me/shop https://smp8.simplex.im/a#PXXkfyKUThgESK8BWN97sRpuk4j9N10s6rbIuUjD1ag", messenger);
            Assert.Equal("https://x.com/shop", social);
            Assert.Equal((null, null, null), ContactMethodHelper.Mirror(new List<ContactItem>()));

            // Reading the columns back together with the rows gives the same four, once each, email first.
            var shown = ContactMethodHelper.Merge(rows.Skip(1), messenger, social, email);
            Assert.Equal(new[] { "Email", "Telegram", "SimpleX", "X" }, shown.Select(ContactMethodHelper.Heading));
        }
}
}
