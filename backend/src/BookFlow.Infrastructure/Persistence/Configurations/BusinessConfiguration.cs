using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class BusinessConfiguration : IEntityTypeConfiguration<Business>
{
    public void Configure(EntityTypeBuilder<Business> builder)
    {
        builder.ToTable("Businesses");

        builder.HasKey(b => b.Id);

        builder.Property(b => b.OwnerId)
            .HasMaxLength(450)
            .IsRequired();

        builder.HasIndex(b => b.OwnerId)
            .IsUnique();

        builder.Property(b => b.Name)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(b => b.Slug)
            .HasMaxLength(100)
            .IsRequired();

        builder.HasIndex(b => b.Slug)
            .IsUnique();

        builder.Property(b => b.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(b => b.TimeZoneId)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(b => b.CurrencyCode)
            .HasMaxLength(10)
            .IsRequired();

        builder.Property(b => b.CurrencySymbol)
            .HasMaxLength(5)
            .IsRequired();

        builder.Property(b => b.Bio)
            .HasMaxLength(2000)
            .IsRequired(false);

        builder.Property(b => b.LogoUrl)
            .HasMaxLength(2048)
            .IsRequired(false);

        builder.Property(b => b.Category)
            .HasMaxLength(100)
            .IsRequired(false);

        builder.Property(b => b.Address)
            .HasMaxLength(500)
            .IsRequired(false);

        builder.Property(b => b.Phone)
            .HasMaxLength(32)
            .IsRequired(false);

        builder.Property(b => b.Email)
            .HasMaxLength(256)
            .IsRequired(false);

        builder.Property(b => b.RowVersion)
            .IsRowVersion();

        builder.HasMany(b => b.Services)
            .WithOne(s => s.Business)
            .HasForeignKey(s => s.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(b => b.Customers)
            .WithOne(c => c.Business)
            .HasForeignKey(c => c.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(b => b.Appointments)
            .WithOne(a => a.Business)
            .HasForeignKey(a => a.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(b => b.WorkingPeriods)
            .WithOne(w => w.Business)
            .HasForeignKey(w => w.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(b => b.UnavailablePeriods)
            .WithOne(u => u.Business)
            .HasForeignKey(u => u.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
