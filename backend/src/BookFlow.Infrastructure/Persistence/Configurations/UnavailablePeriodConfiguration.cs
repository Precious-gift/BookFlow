using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class UnavailablePeriodConfiguration : IEntityTypeConfiguration<UnavailablePeriod>
{
    public void Configure(EntityTypeBuilder<UnavailablePeriod> builder)
    {
        builder.ToTable("UnavailablePeriods");

        builder.HasKey(u => u.Id);

        builder.Property(u => u.BusinessId)
            .IsRequired();

        // datetime2 preserves UTC ticks but has no kind metadata on read.
        var utcTimestamp = new ValueConverter<DateTime, DateTime>(
            value => RequireUtc(value),
            stored => DateTime.SpecifyKind(stored, DateTimeKind.Utc));

        builder.Property(u => u.StartDateTime)
            .HasConversion(utcTimestamp)
            .IsRequired();

        builder.Property(u => u.EndDateTime)
            .HasConversion(utcTimestamp)
            .IsRequired();

        builder.Property(u => u.Reason)
            .HasMaxLength(500)
            .IsRequired(false);

        builder.HasAlternateKey(u => new { u.Id, u.BusinessId });

        builder.HasOne(u => u.Business)
            .WithMany(b => b.UnavailablePeriods)
            .HasForeignKey(u => u.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static DateTime RequireUtc(DateTime value) => value.Kind == DateTimeKind.Utc
        ? value
        : throw new InvalidOperationException("Unavailable period timestamps must be UTC.");
}
