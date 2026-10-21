using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("Appointments");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.BusinessId)
            .IsRequired();

        builder.Property(a => a.CustomerId)
            .IsRequired();

        builder.Property(a => a.ServiceId)
            .IsRequired();

        builder.Property(a => a.ReferenceCode)
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(a => a.StartTime)
            .IsRequired();

        builder.Property(a => a.EndTime)
            .IsRequired();

        builder.Property(a => a.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(a => a.ServiceNameSnapshot)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(a => a.ServicePriceSnapshot)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(a => a.ServiceDurationSnapshot)
            .IsRequired();

        builder.Property(a => a.RowVersion)
            .IsRowVersion();

        builder.HasAlternateKey(a => new { a.Id, a.BusinessId });

        builder.HasIndex(a => new { a.BusinessId, a.ReferenceCode })
            .IsUnique();

        builder.HasOne(a => a.Business)
            .WithMany(b => b.Appointments)
            .HasForeignKey(a => a.BusinessId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.Customer)
            .WithMany(c => c.Appointments)
            .HasForeignKey(a => new { a.CustomerId, a.BusinessId })
            .HasPrincipalKey(c => new { c.Id, c.BusinessId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.Service)
            .WithMany(s => s.Appointments)
            .HasForeignKey(a => new { a.ServiceId, a.BusinessId })
            .HasPrincipalKey(s => new { s.Id, s.BusinessId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
