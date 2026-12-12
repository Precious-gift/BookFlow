using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.BusinessId)
            .IsRequired();

        builder.Property(c => c.Name)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(c => c.NormalizedPhone)
            .UseCollation("Latin1_General_100_BIN2")
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(c => c.IsPhoneValid)
            .IsRequired();

        builder.Property(c => c.Email)
            .HasMaxLength(256)
            .IsRequired(false);

        builder.Property(c => c.Notes)
            .HasMaxLength(2000)
            .IsRequired(false);

        builder.HasAlternateKey(c => new { c.Id, c.BusinessId });

        builder.HasIndex(c => new { c.BusinessId, c.NormalizedPhone, c.IsPhoneValid })
            .IsUnique();

        builder.HasOne(c => c.Business)
            .WithMany(b => b.Customers)
            .HasForeignKey(c => c.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(c => c.Appointments)
            .WithOne(a => a.Customer)
            .HasForeignKey(a => new { a.CustomerId, a.BusinessId })
            .HasPrincipalKey(c => new { c.Id, c.BusinessId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
