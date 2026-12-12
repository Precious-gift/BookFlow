using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Tests;

public class UnavailablePeriodPersistenceTests
{
    [Fact]
    public async Task MultiDayBlock_RoundTripsUtcBoundsAtTickPrecision()
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer($@"Server=(localdb)\mssqllocaldb;Database=BookFlow_Test_UnavailablePeriods_{Guid.NewGuid():N};Integrated Security=true;TrustServerCertificate=true")
            .Options;
        await using var db = new BookFlowDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var owner = new ApplicationUser { UserName = "owner" };
            var business = new Business
            {
                OwnerId = owner.Id, Name = "Test", Slug = "test",
                TimeZoneId = "Africa/Lagos", CurrencyCode = "NGN", CurrencySymbol = "₦"
            };
            var start = new DateTime(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc).AddTicks(1234567);
            var period = new UnavailablePeriod
            {
                Business = business, StartDateTime = start, EndDateTime = start.AddDays(2).AddTicks(1),
                Reason = "Holiday closure"
            };
            db.Users.Add(owner);
            db.UnavailablePeriods.Add(period);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var stored = await db.UnavailablePeriods.AsNoTracking().SingleAsync();
            Assert.Equal(period.Id, stored.Id);
            Assert.Equal(business.Id, stored.BusinessId);
            Assert.Equal(period.Reason, stored.Reason);
            Assert.Equal(period.StartDateTime.Ticks, stored.StartDateTime.Ticks);
            Assert.Equal(period.EndDateTime.Ticks, stored.EndDateTime.Ticks);
            Assert.Equal(DateTimeKind.Utc, stored.StartDateTime.Kind);
            Assert.Equal(DateTimeKind.Utc, stored.EndDateTime.Kind);
            Assert.Empty(UnavailablePeriodValidator.Validate(stored));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData(nameof(UnavailablePeriod.StartDateTime), DateTimeKind.Local)]
    [InlineData(nameof(UnavailablePeriod.EndDateTime), DateTimeKind.Unspecified)]
    public void UtcMapping_RejectsAmbiguousWrites(string propertyName, DateTimeKind kind)
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>().UseSqlServer().Options;
        using var db = new BookFlowDbContext(options);
        var entity = db.Model.FindEntityType(typeof(UnavailablePeriod))!;
        var converter = entity.FindProperty(propertyName)!.GetValueConverter()!;
        var value = new DateTime(2026, 12, 15, 9, 0, 0, kind);
        Assert.Throws<InvalidOperationException>(() => converter.ConvertToProvider(value));
    }
}
