using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookFlow.Infrastructure.Tests;

public class CompositeForeignKeyAndTenantConstraintTests
{
    private static BookFlowDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer("Server=dummy;Database=BookFlowTestDb;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        return new BookFlowDbContext(options);
    }

    [Fact]
    public void Appointment_HasCompositeForeignKey_ToCustomer_EnforcingTenantIsolation()
    {
        using var context = CreateDbContext();
        var appointmentEntity = context.Model.FindEntityType(typeof(Appointment));
        Assert.NotNull(appointmentEntity);

        var customerFk = appointmentEntity.GetForeignKeys()
            .FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Customer));

        Assert.NotNull(customerFk);
        var fkPropertyNames = customerFk.Properties.Select(p => p.Name).ToList();
        Assert.Equal(new[] { nameof(Appointment.CustomerId), nameof(Appointment.BusinessId) }, fkPropertyNames);

        var principalPropertyNames = customerFk.PrincipalKey.Properties.Select(p => p.Name).ToList();
        Assert.Equal(new[] { nameof(Customer.Id), nameof(Customer.BusinessId) }, principalPropertyNames);

        Assert.Equal(DeleteBehavior.Restrict, customerFk.DeleteBehavior);
    }

    [Fact]
    public void Appointment_HasCompositeForeignKey_ToService_EnforcingTenantIsolation()
    {
        using var context = CreateDbContext();
        var appointmentEntity = context.Model.FindEntityType(typeof(Appointment));
        Assert.NotNull(appointmentEntity);

        var serviceFk = appointmentEntity.GetForeignKeys()
            .FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Service));

        Assert.NotNull(serviceFk);
        var fkPropertyNames = serviceFk.Properties.Select(p => p.Name).ToList();
        Assert.Equal(new[] { nameof(Appointment.ServiceId), nameof(Appointment.BusinessId) }, fkPropertyNames);

        var principalPropertyNames = serviceFk.PrincipalKey.Properties.Select(p => p.Name).ToList();
        Assert.Equal(new[] { nameof(Service.Id), nameof(Service.BusinessId) }, principalPropertyNames);

        Assert.Equal(DeleteBehavior.Restrict, serviceFk.DeleteBehavior);
    }

    [Fact]
    public void Appointment_ForeignKeys_SpecifyRestrictDeleteBehavior()
    {
        using var context = CreateDbContext();
        var appointmentEntity = context.Model.FindEntityType(typeof(Appointment));
        Assert.NotNull(appointmentEntity);

        var foreignKeys = appointmentEntity.GetForeignKeys().ToList();
        Assert.NotEmpty(foreignKeys);

        foreach (var fk in foreignKeys)
        {
            Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
        }
    }

    [Theory]
    [InlineData(typeof(Service))]
    [InlineData(typeof(Customer))]
    [InlineData(typeof(Appointment))]
    [InlineData(typeof(WorkingPeriod))]
    [InlineData(typeof(UnavailablePeriod))]
    public void TenantChildEntities_HaveCompositeAlternateKey_OnIdAndBusinessId(Type entityType)
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(entityType);
        Assert.NotNull(entity);

        var alternateKeys = entity.GetKeys()
            .Where(k => !k.IsPrimaryKey())
            .ToList();

        var compositeKey = alternateKeys.FirstOrDefault(k =>
            k.Properties.Count == 2 &&
            k.Properties.Any(p => p.Name == "Id") &&
            k.Properties.Any(p => p.Name == "BusinessId"));

        Assert.NotNull(compositeKey);
    }

    [Fact]
    public void Customer_EnforcesUniqueIndex_OnBusinessId_NormalizedPhone_IsPhoneValid()
    {
        using var context = CreateDbContext();
        var customerEntity = context.Model.FindEntityType(typeof(Customer));
        Assert.NotNull(customerEntity);

        var uniqueIndex = customerEntity.GetIndexes().FirstOrDefault(i =>
            i.IsUnique &&
            i.Properties.Count == 3 &&
            i.Properties.Any(p => p.Name == nameof(Customer.BusinessId)) &&
            i.Properties.Any(p => p.Name == nameof(Customer.NormalizedPhone)) &&
            i.Properties.Any(p => p.Name == nameof(Customer.IsPhoneValid)));

        Assert.NotNull(uniqueIndex);
    }

    [Fact]
    public void Appointment_EnforcesUniqueIndex_OnBusinessId_ReferenceCode()
    {
        using var context = CreateDbContext();
        var appointmentEntity = context.Model.FindEntityType(typeof(Appointment));
        Assert.NotNull(appointmentEntity);

        var uniqueIndex = appointmentEntity.GetIndexes().FirstOrDefault(i =>
            i.IsUnique &&
            i.Properties.Count == 2 &&
            i.Properties.Any(p => p.Name == nameof(Appointment.BusinessId)) &&
            i.Properties.Any(p => p.Name == nameof(Appointment.ReferenceCode)));

        Assert.NotNull(uniqueIndex);
    }

    [Fact]
    public void Business_EnforcesUniqueIndexes_OnOwnerId_And_Slug()
    {
        using var context = CreateDbContext();
        var businessEntity = context.Model.FindEntityType(typeof(Business));
        Assert.NotNull(businessEntity);

        var ownerIndex = businessEntity.GetIndexes().FirstOrDefault(i =>
            i.IsUnique &&
            i.Properties.Count == 1 &&
            i.Properties.Any(p => p.Name == nameof(Business.OwnerId)));
        Assert.NotNull(ownerIndex);

        var slugIndex = businessEntity.GetIndexes().FirstOrDefault(i =>
            i.IsUnique &&
            i.Properties.Count == 1 &&
            i.Properties.Any(p => p.Name == nameof(Business.Slug)));
        Assert.NotNull(slugIndex);
    }
}
