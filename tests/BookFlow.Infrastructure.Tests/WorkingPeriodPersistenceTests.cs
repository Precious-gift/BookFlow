using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BookFlow.Infrastructure.Tests;

public class WorkingPeriodPersistenceTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261204164339_AddBusinessContactInformation";
    private const string MidnightMigration = "20261207165658_AddWorkingPeriodMidnightBoundary";
    private readonly BookFlowDbContext db = new(new DbContextOptionsBuilder<BookFlowDbContext>()
        .UseSqlServer($@"Server=(localdb)\mssqllocaldb;Database=BookFlow_Test_WorkingPeriods_{Guid.NewGuid():N};Integrated Security=true;TrustServerCertificate=true")
        .Options);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        try
        {
            await db.Database.EnsureDeletedAsync();
        }
        finally
        {
            await db.DisposeAsync();
        }
    }

    [Fact]
    public async Task MidnightMigration_PreservesExistingRowAndDefaultsFlagToFalse()
    {
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        Assert.DoesNotContain(MidnightMigration, await db.Database.GetAppliedMigrationsAsync());
        var businessId = await CreateBusinessAsync();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO WorkingPeriods (Id, BusinessId, DayOfWeek, StartTime, EndTime)
            VALUES ({id}, {businessId}, 1, '09:00:00.0000001', '17:00:00.0000007')
            """);

        await migrator.MigrateAsync(MidnightMigration);
        Assert.Contains(MidnightMigration, await db.Database.GetAppliedMigrationsAsync());
        var period = await db.WorkingPeriods.AsNoTracking().SingleAsync();
        Assert.Equal(id, period.Id);
        Assert.Equal(businessId, period.BusinessId);
        Assert.Equal(DayOfWeek.Monday, period.DayOfWeek);
        Assert.Equal(new TimeOnly(9 * TimeSpan.TicksPerHour + 1), period.StartTime);
        Assert.Equal(new TimeOnly(17 * TimeSpan.TicksPerHour + 7), period.EndTime);
        Assert.False(period.EndsAtMidnight);
        Assert.Equal(period.EndTime.Ticks, period.GetEffectiveEndTicks());
        Assert.Empty(WorkingPeriodValidator.Validate(period));
    }

    [Fact]
    public async Task CanonicalWeeklyPeriods_RoundTripAtFullTickPrecision()
    {
        await db.GetService<IMigrator>().MigrateAsync(MidnightMigration);
        var businessId = await CreateBusinessAsync();
        WorkingPeriod[] periods = [
            new()
            {
                DayOfWeek = DayOfWeek.Monday,
                StartTime = new TimeOnly(9 * TimeSpan.TicksPerHour + 1),
                EndTime = new TimeOnly(17 * TimeSpan.TicksPerHour + 7)
            },
            new() { DayOfWeek = DayOfWeek.Monday, StartTime = new TimeOnly(22, 0), EndsAtMidnight = true },
            new() { DayOfWeek = DayOfWeek.Tuesday, EndTime = new TimeOnly(2, 0) },
            new() { DayOfWeek = DayOfWeek.Wednesday, EndsAtMidnight = true }
        ];
        foreach (var period in periods)
            period.BusinessId = businessId;
        db.WorkingPeriods.AddRange(periods);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var stored = await db.WorkingPeriods.AsNoTracking().ToDictionaryAsync(p => p.Id);
        Assert.Equal(periods.Length, stored.Count);
        foreach (var original in periods)
        {
            var row = stored[original.Id];
            Assert.Equal(businessId, row.BusinessId);
            Assert.Equal(original.DayOfWeek, row.DayOfWeek);
            Assert.Equal(original.StartTime, row.StartTime);
            Assert.Equal(original.EndTime, row.EndTime);
            Assert.Equal(original.EndsAtMidnight, row.EndsAtMidnight);
            Assert.Equal(original.GetEffectiveEndTicks(), row.GetEffectiveEndTicks());
        }
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule(stored.Values));
    }

    private async Task<Guid> CreateBusinessAsync()
    {
        var owner = new ApplicationUser { UserName = "owner" };
        var business = new Business
        {
            OwnerId = owner.Id,
            Name = "Test",
            Slug = "test",
            TimeZoneId = "Africa/Lagos",
            CurrencyCode = "NGN",
            CurrencySymbol = "₦"
        };
        db.Users.Add(owner);
        db.Businesses.Add(business);
        await db.SaveChangesAsync();
        return business.Id;
    }
}
