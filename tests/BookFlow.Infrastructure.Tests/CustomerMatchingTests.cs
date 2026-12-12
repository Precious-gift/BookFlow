using System.Data;
using BookFlow.Application.Services;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Services;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Tests;

public class CustomerMatchingTests : IAsyncLifetime
{
    private readonly string connection = $@"Server=(localdb)\mssqllocaldb;Database=BookFlow_Test_T30_{Guid.NewGuid():N};Integrated Security=true;TrustServerCertificate=true";
    private Guid first;
    private Guid second;
    private BookFlowDbContext CreateDb() => new(new DbContextOptionsBuilder<BookFlowDbContext>().UseSqlServer(connection).Options);
    private static CustomerMatchingService Service(BookFlowDbContext db) => new(new CustomerMatchingStore(db), new PhoneNormalizationService());

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
        var a = new ApplicationUser { UserName = "a" };
        var b = new ApplicationUser { UserName = "b" };
        var ba = new Business { OwnerId = a.Id, Name = "A", Slug = "a", TimeZoneId = "Africa/Lagos", CurrencyCode = "NGN", CurrencySymbol = "N" };
        var bb = new Business { OwnerId = b.Id, Name = "B", Slug = "b", TimeZoneId = "Africa/Lagos", CurrencyCode = "NGN", CurrencySymbol = "N" };
        db.Users.AddRange(a, b);
        db.Businesses.AddRange(ba, bb);
        await db.SaveChangesAsync();
        first = ba.Id; second = bb.Id;
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDb();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task MatchingIsTenantScopedAndUpdatesOnlySuppliedValues()
    {
        await using var db = CreateDb();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var service = Service(db);
        var original = await service.MatchAsync(first, "+1 650 253 0000", "Jane", "jane@example.com");
        var same = await service.MatchAsync(first, "+1 (650) 253-0000", "Janet");
        var other = await service.MatchAsync(second, "+1 650 253 0000", "Other");
        Assert.Equal(original.Id, same.Id);
        Assert.NotEqual(original.Id, other.Id);
        Assert.Equal("Janet", same.Name);
        Assert.Equal("jane@example.com", same.Email);
        await tx.CommitAsync();
    }

    [Fact]
    public async Task UniquenessAndValidityAreEnforcedByDatabase()
    {
        await using var db = CreateDb();
        db.Customers.AddRange(new Customer { BusinessId = first, Name = "A", NormalizedPhone = "123", IsPhoneValid = true }, new Customer { BusinessId = first, Name = "B", NormalizedPhone = "123", IsPhoneValid = false });
        await db.SaveChangesAsync();
        db.Customers.Add(new Customer { BusinessId = first, Name = "C", NormalizedPhone = "123", IsPhoneValid = false });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task CallerRollbackRemovesCustomer()
    {
        await using (var db = CreateDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Service(db).MatchAsync(first, "+1 650 253 0000", "Jane");
            await tx.RollbackAsync();
        }
        await using var check = CreateDb();
        Assert.Empty(await check.Customers.ToListAsync());
    }

    [Fact]
    public async Task ConcurrentCallsReturnSameCustomer()
    {
        async Task<Guid> Match(string phone)
        {
            await using var db = CreateDb();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var customer = await Service(db).MatchAsync(first, phone, "Jane");
            await tx.CommitAsync();
            return customer.Id;
        }
        var ids = await Task.WhenAll(Match("+1 650 253 0000"), Match("+1 (650) 253-0000"));
        Assert.Equal(ids[0], ids[1]);
        await using var check = CreateDb();
        Assert.Single(await check.Customers.ToListAsync());
    }
}
