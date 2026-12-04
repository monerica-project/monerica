using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.SponsoredListings;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Web.Tests.Sponsorship
{
    // Slot holds follow their payment: a fully received payment keeps its slot for as long as it
    // is confirming (hours, sometimes a day or two); a partial or unpaid one never does; and a
    // sponsorship that has gone live gives its hold back.
    public class SlotHoldPaymentAlignmentTests
    {
        private const string MainGroup = "MainSponsor-0";

        [Theory]
        [InlineData(5)]
        [InlineData(26)]
        [InlineData(47)]
        public async Task FullPaymentStillConfirming_KeepsTheSlot_HoursAndDaysLater(int hoursSinceCheckout)
        {
            using var db = NewDb();

            // Checkout N hours ago; the "full amount received" webhook stretched the hold to +2 h, long gone.
            var made = DateTime.UtcNow.AddHours(-hoursSinceCheckout);
            var guid = await SeedAsync(db, PaymentStatus.Pending, made, holdEnds: made.AddHours(2), liveListingId: null);

            Assert.Equal(1, await new SponsoredListingReservationRepository(db).GetActiveReservationsCountAsync(MainGroup));
            var hold = await db.SponsoredListingReservations.AsNoTracking().SingleAsync(r => r.ReservationGuid == guid);
            Assert.True(hold.ExpirationDateTime > DateTime.UtcNow.AddMinutes(30));
        }

        [Fact]
        public async Task PendingWithoutTheFullPaymentStretch_IsNotKept()
        {
            using var db = NewDb();

            // Status Pending but the hold never got the full-payment stretch (a part payment): normal 15 minutes only.
            var made = DateTime.UtcNow.AddHours(-1);
            await SeedAsync(db, PaymentStatus.Pending, made, holdEnds: made.AddMinutes(15), liveListingId: null);

            Assert.Equal(0, await new SponsoredListingReservationRepository(db).GetActiveReservationsCountAsync(MainGroup));
        }

        [Fact]
        public async Task PendingForever_StopsHoldingAfterThreeDays()
        {
            using var db = NewDb();
            var made = DateTime.UtcNow.AddHours(-80);
            await SeedAsync(db, PaymentStatus.Pending, made, holdEnds: made.AddHours(2), liveListingId: null);

            Assert.Equal(0, await new SponsoredListingReservationRepository(db).GetActiveReservationsCountAsync(MainGroup));
        }

        [Fact]
        public async Task SponsorshipLive_GivesItsHoldBack_SoTheSlotIsCountedOnce()
        {
            using var db = NewDb();
            var made = DateTime.UtcNow.AddMinutes(-20);
            await SeedAsync(db, PaymentStatus.Paid, made, holdEnds: made.AddHours(2), liveListingId: 7);

            Assert.Equal(0, await new SponsoredListingReservationRepository(db).GetActiveReservationsCountAsync(MainGroup));
        }

        [Fact]
        public async Task CheckoutInProgress_StillHolds()
        {
            using var db = NewDb();
            var made = DateTime.UtcNow.AddMinutes(-3);
            await SeedAsync(db, PaymentStatus.InvoiceCreated, made, holdEnds: made.AddMinutes(15), liveListingId: null);

            Assert.Equal(1, await new SponsoredListingReservationRepository(db).GetActiveReservationsCountAsync(MainGroup));
        }

        private static ApplicationDbContext NewDb() =>
            new (new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase($"hold-align-{Guid.NewGuid()}").Options);

        private static async Task<Guid> SeedAsync(ApplicationDbContext db, PaymentStatus status, DateTime made, DateTime holdEnds, int? liveListingId)
        {
            var guid = Guid.NewGuid();
            var hold = new SponsoredListingReservation
            {
                ReservationGuid = guid,
                ReservationGroup = MainGroup,
                ExpirationDateTime = holdEnds,
                Details = "Type=MainSponsor; ListingId=10; ListingName=\"x\"",
            };
            var invoice = new SponsoredListingInvoice
            {
                InvoiceId = Guid.NewGuid(),
                DirectoryEntryId = 10,
                SponsorshipType = SponsorshipType.MainSponsor,
                PaymentStatus = status,
                ReservationGuid = guid,
                SponsoredListingId = liveListingId,
            };
            db.SponsoredListingReservations.Add(hold);
            db.SponsoredListingInvoices.Add(invoice);
            await db.SaveChangesAsync();

            // The context stamps "now" on insert; move both back to when the checkout happened.
            hold.CreateDate = made;
            invoice.CreateDate = made;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            return guid;
        }
    }
}
