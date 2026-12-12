using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace BookFlow.Infrastructure.Tests;

public class ModelValidationTests
{
    private static BookFlowDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer("Server=dummy;Database=BookFlowTestDb;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        return new BookFlowDbContext(options);
    }

    [Fact]
    public void DbContext_ModelCreation_SucceedsWithoutMetadataErrors()
    {
        using var context = CreateDbContext();

        // Accessing Model forces EF Core to compile and validate the entire ModelBuilder graph
        var model = context.Model;

        Assert.NotNull(model);
    }

    [Fact]
    public void DbContext_ContainsAllEntities()
    {
        using var context = CreateDbContext();
        var model = context.Model;

        var expectedEntities = new[]
        {
            typeof(ApplicationUser),
            typeof(Business),
            typeof(Service),
            typeof(Customer),
            typeof(Appointment),
            typeof(WorkingPeriod),
            typeof(UnavailablePeriod)
        };

        foreach (var entityType in expectedEntities)
        {
            var found = model.FindEntityType(entityType);
            Assert.NotNull(found);
        }
    }

    [Fact]
    public void DomainAssembly_HasZeroExternalDependencies()
    {
        var domainAssembly = typeof(Business).Assembly;
        var referencedAssemblies = domainAssembly.GetReferencedAssemblies();

        // Strictly verify that Domain does not reference Identity or EF Core
        Assert.DoesNotContain(referencedAssemblies, a => a.Name?.Contains("Identity", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(referencedAssemblies, a => a.Name?.Contains("EntityFramework", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void ApplicationUser_Configuration_EnforcesPropertiesAndTable()
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(typeof(ApplicationUser));
        Assert.NotNull(entity);

        Assert.Equal("AspNetUsers", entity.GetTableName());

        var idProp = entity.FindProperty(nameof(ApplicationUser.Id));
        Assert.NotNull(idProp);
        Assert.False(idProp.IsNullable);
        Assert.Equal(450, idProp.GetMaxLength());

        var emailProp = entity.FindProperty(nameof(ApplicationUser.Email));
        Assert.NotNull(emailProp);
        Assert.Equal(256, emailProp.GetMaxLength());

        // Verify 1:1 foreign key relationship to Business on Business.OwnerId
        var businessEntity = context.Model.FindEntityType(typeof(Business));
        Assert.NotNull(businessEntity);

        var ownerFk = businessEntity.GetForeignKeys()
            .FirstOrDefault(fk => fk.PrincipalEntityType == entity && fk.Properties.Any(p => p.Name == nameof(Business.OwnerId)));
        Assert.NotNull(ownerFk);
        Assert.True(ownerFk.IsUnique);
        Assert.Equal(DeleteBehavior.Restrict, ownerFk.DeleteBehavior);
    }

    [Fact]
    public void Business_Configuration_EnforcesPropertiesAndConstraints()
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(typeof(Business));
        Assert.NotNull(entity);

        Assert.Equal("Businesses", entity.GetTableName());

        var ownerIdProp = entity.FindProperty(nameof(Business.OwnerId));
        Assert.NotNull(ownerIdProp);
        Assert.False(ownerIdProp.IsNullable);
        Assert.Equal(450, ownerIdProp.GetMaxLength());

        var nameProp = entity.FindProperty(nameof(Business.Name));
        Assert.NotNull(nameProp);
        Assert.False(nameProp.IsNullable);
        Assert.Equal(100, nameProp.GetMaxLength());

        var slugProp = entity.FindProperty(nameof(Business.Slug));
        Assert.NotNull(slugProp);
        Assert.False(slugProp.IsNullable);
        Assert.Equal(100, slugProp.GetMaxLength());

        var timeZoneProp = entity.FindProperty(nameof(Business.TimeZoneId));
        Assert.NotNull(timeZoneProp);
        Assert.False(timeZoneProp.IsNullable);
        Assert.Equal(100, timeZoneProp.GetMaxLength());

        var currencyCodeProp = entity.FindProperty(nameof(Business.CurrencyCode));
        Assert.NotNull(currencyCodeProp);
        Assert.False(currencyCodeProp.IsNullable);
        Assert.Equal(10, currencyCodeProp.GetMaxLength());

        var currencySymbolProp = entity.FindProperty(nameof(Business.CurrencySymbol));
        Assert.NotNull(currencySymbolProp);
        Assert.False(currencySymbolProp.IsNullable);
        Assert.Equal(5, currencySymbolProp.GetMaxLength());

        var bioProp = entity.FindProperty(nameof(Business.Bio));
        Assert.NotNull(bioProp);
        Assert.True(bioProp.IsNullable);
        Assert.Equal(2000, bioProp.GetMaxLength());

        var logoUrlProp = entity.FindProperty(nameof(Business.LogoUrl));
        Assert.NotNull(logoUrlProp);
        Assert.True(logoUrlProp.IsNullable);
        Assert.Equal(2048, logoUrlProp.GetMaxLength());

        var categoryProp = entity.FindProperty(nameof(Business.Category));
        Assert.NotNull(categoryProp);
        Assert.True(categoryProp.IsNullable);
        Assert.Equal(100, categoryProp.GetMaxLength());

        var addressProp = entity.FindProperty(nameof(Business.Address));
        Assert.NotNull(addressProp);
        Assert.True(addressProp.IsNullable);
        Assert.Equal(500, addressProp.GetMaxLength());

        var phoneProp = entity.FindProperty(nameof(Business.Phone));
        Assert.NotNull(phoneProp);
        Assert.True(phoneProp.IsNullable);
        Assert.Equal(32, phoneProp.GetMaxLength());

        var businessEmailProp = entity.FindProperty(nameof(Business.Email));
        Assert.NotNull(businessEmailProp);
        Assert.True(businessEmailProp.IsNullable);
        Assert.Equal(256, businessEmailProp.GetMaxLength());

        var rowVersionProp = entity.FindProperty(nameof(Business.RowVersion));
        Assert.NotNull(rowVersionProp);
        Assert.True(rowVersionProp.IsConcurrencyToken);

        // Verify unique index on Slug
        var slugIndex = entity.GetIndexes().FirstOrDefault(i => i.Properties.Any(p => p.Name == nameof(Business.Slug)));
        Assert.NotNull(slugIndex);
        Assert.True(slugIndex.IsUnique);
    }

    [Fact]
    public void Service_Configuration_EnforcesPropertiesAndConstraints()
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(typeof(Service));
        Assert.NotNull(entity);

        Assert.Equal("Services", entity.GetTableName());

        var nameProp = entity.FindProperty(nameof(Service.Name));
        Assert.NotNull(nameProp);
        Assert.False(nameProp.IsNullable);
        Assert.Equal(100, nameProp.GetMaxLength());

        var priceProp = entity.FindProperty(nameof(Service.Price));
        Assert.NotNull(priceProp);
        Assert.False(priceProp.IsNullable);
        Assert.Equal(18, priceProp.GetPrecision());
        Assert.Equal(2, priceProp.GetScale());

        var durationProp = entity.FindProperty(nameof(Service.DurationMinutes));
        Assert.NotNull(durationProp);
        Assert.False(durationProp.IsNullable);
    }

    [Fact]
    public void Customer_Configuration_EnforcesPropertiesAndConstraints()
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(typeof(Customer));
        Assert.NotNull(entity);

        Assert.Equal("Customers", entity.GetTableName());

        var nameProp = entity.FindProperty(nameof(Customer.Name));
        Assert.NotNull(nameProp);
        Assert.False(nameProp.IsNullable);
        Assert.Equal(100, nameProp.GetMaxLength());

        var phoneProp = entity.FindProperty(nameof(Customer.NormalizedPhone));
        Assert.NotNull(phoneProp);
        Assert.False(phoneProp.IsNullable);
        Assert.Equal(50, phoneProp.GetMaxLength());

        var phoneValidProp = entity.FindProperty(nameof(Customer.IsPhoneValid));
        Assert.NotNull(phoneValidProp);
        Assert.False(phoneValidProp.IsNullable);

        var emailProp = entity.FindProperty(nameof(Customer.Email));
        Assert.NotNull(emailProp);
        Assert.True(emailProp.IsNullable);
        Assert.Equal(256, emailProp.GetMaxLength());

        var notesProp = entity.FindProperty(nameof(Customer.Notes));
        Assert.NotNull(notesProp);
        Assert.True(notesProp.IsNullable);
        Assert.Equal(2000, notesProp.GetMaxLength());
    }

    [Fact]
    public void Appointment_Configuration_EnforcesPropertiesAndConstraints()
    {
        using var context = CreateDbContext();
        var entity = context.Model.FindEntityType(typeof(Appointment));
        Assert.NotNull(entity);

        Assert.Equal("Appointments", entity.GetTableName());

        var refCodeProp = entity.FindProperty(nameof(Appointment.ReferenceCode));
        Assert.NotNull(refCodeProp);
        Assert.False(refCodeProp.IsNullable);
        Assert.Equal(50, refCodeProp.GetMaxLength());

        var statusProp = entity.FindProperty(nameof(Appointment.Status));
        Assert.NotNull(statusProp);
        Assert.False(statusProp.IsNullable);
        Assert.Equal(20, statusProp.GetMaxLength());

        var nameSnapshotProp = entity.FindProperty(nameof(Appointment.ServiceNameSnapshot));
        Assert.NotNull(nameSnapshotProp);
        Assert.False(nameSnapshotProp.IsNullable);
        Assert.Equal(100, nameSnapshotProp.GetMaxLength());

        var priceSnapshotProp = entity.FindProperty(nameof(Appointment.ServicePriceSnapshot));
        Assert.NotNull(priceSnapshotProp);
        Assert.False(priceSnapshotProp.IsNullable);
        Assert.Equal(18, priceSnapshotProp.GetPrecision());
        Assert.Equal(2, priceSnapshotProp.GetScale());

        var rowVersionProp = entity.FindProperty(nameof(Appointment.RowVersion));
        Assert.NotNull(rowVersionProp);
        Assert.True(rowVersionProp.IsConcurrencyToken);

        // Foreign keys to Service, Customer, and Business must have DeleteBehavior.Restrict
        var customerFk = entity.GetForeignKeys().FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Customer));
        Assert.NotNull(customerFk);
        Assert.Equal(DeleteBehavior.Restrict, customerFk.DeleteBehavior);

        var serviceFk = entity.GetForeignKeys().FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Service));
        Assert.NotNull(serviceFk);
        Assert.Equal(DeleteBehavior.Restrict, serviceFk.DeleteBehavior);

        var businessFk = entity.GetForeignKeys().FirstOrDefault(fk => fk.PrincipalEntityType.ClrType == typeof(Business));
        Assert.NotNull(businessFk);
        Assert.Equal(DeleteBehavior.Restrict, businessFk.DeleteBehavior);
    }

    [Fact]
    public void WorkingPeriod_And_UnavailablePeriod_Configurations_EnforceProperties()
    {
        using var context = CreateDbContext();
        var model = context.Model;

        var workingPeriodEntity = model.FindEntityType(typeof(WorkingPeriod));
        Assert.NotNull(workingPeriodEntity);
        Assert.Equal("WorkingPeriods", workingPeriodEntity.GetTableName());

        var dayOfWeekProp = workingPeriodEntity.FindProperty(nameof(WorkingPeriod.DayOfWeek));
        Assert.NotNull(dayOfWeekProp);
        Assert.False(dayOfWeekProp.IsNullable);

        var startTimeProp = workingPeriodEntity.FindProperty(nameof(WorkingPeriod.StartTime));
        Assert.NotNull(startTimeProp);
        Assert.False(startTimeProp.IsNullable);

        var endTimeProp = workingPeriodEntity.FindProperty(nameof(WorkingPeriod.EndTime));
        Assert.NotNull(endTimeProp);
        Assert.False(endTimeProp.IsNullable);
        Assert.Equal("time", startTimeProp.GetColumnType());
        Assert.Equal("time", endTimeProp.GetColumnType());

        var midnight = workingPeriodEntity.FindProperty(nameof(WorkingPeriod.EndsAtMidnight));
        Assert.NotNull(midnight);
        Assert.False(midnight.IsNullable);
        Assert.Equal("bit", midnight.GetColumnType());
        Assert.Equal(false, midnight.GetDefaultValue());

        Assert.Equal(nameof(WorkingPeriod.Id), Assert.Single(workingPeriodEntity.FindPrimaryKey()!.Properties).Name);
        var businessIndex = Assert.Single(workingPeriodEntity.GetIndexes());
        Assert.False(businessIndex.IsUnique);
        Assert.Equal(nameof(WorkingPeriod.BusinessId), Assert.Single(businessIndex.Properties).Name);
        var businessFk = Assert.Single(workingPeriodEntity.GetForeignKeys());
        Assert.Equal(typeof(Business), businessFk.PrincipalEntityType.ClrType);
        Assert.Equal(nameof(WorkingPeriod.BusinessId), Assert.Single(businessFk.Properties).Name);
        Assert.Equal(DeleteBehavior.Cascade, businessFk.DeleteBehavior);

        var unavailablePeriodEntity = model.FindEntityType(typeof(UnavailablePeriod));
        Assert.NotNull(unavailablePeriodEntity);
        Assert.Equal("UnavailablePeriods", unavailablePeriodEntity.GetTableName());

        var startDateTimeProp = unavailablePeriodEntity.FindProperty(nameof(UnavailablePeriod.StartDateTime));
        Assert.NotNull(startDateTimeProp);
        Assert.False(startDateTimeProp.IsNullable);
        Assert.Equal("datetime2", startDateTimeProp.GetColumnType());

        var endDateTimeProp = unavailablePeriodEntity.FindProperty(nameof(UnavailablePeriod.EndDateTime));
        Assert.NotNull(endDateTimeProp);
        Assert.False(endDateTimeProp.IsNullable);
        Assert.Equal("datetime2", endDateTimeProp.GetColumnType());

        var reasonProp = unavailablePeriodEntity.FindProperty(nameof(UnavailablePeriod.Reason));
        Assert.NotNull(reasonProp);
        Assert.True(reasonProp.IsNullable);
        Assert.Equal(500, reasonProp.GetMaxLength());
        Assert.Equal(nameof(UnavailablePeriod.Id), Assert.Single(unavailablePeriodEntity.FindPrimaryKey()!.Properties).Name);
        var unavailableIndex = Assert.Single(unavailablePeriodEntity.GetIndexes());
        Assert.False(unavailableIndex.IsUnique);
        Assert.Equal(nameof(UnavailablePeriod.BusinessId), Assert.Single(unavailableIndex.Properties).Name);
        var unavailableFk = Assert.Single(unavailablePeriodEntity.GetForeignKeys());
        Assert.True(unavailableFk.IsRequired);
        Assert.Equal(typeof(Business), unavailableFk.PrincipalEntityType.ClrType);
        Assert.Equal(nameof(UnavailablePeriod.BusinessId), Assert.Single(unavailableFk.Properties).Name);
        Assert.Equal(DeleteBehavior.Cascade, unavailableFk.DeleteBehavior);
    }
}
