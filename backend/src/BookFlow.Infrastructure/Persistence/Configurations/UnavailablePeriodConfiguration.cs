using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class UnavailablePeriodConfiguration : IEntityTypeConfiguration<UnavailablePeriod>
{
    public void Configure(EntityTypeBuilder<UnavailablePeriod> builder)
    {
        builder.ToTable("UnavailablePeriods");

        builder.HasKey(u => u.Id);

        builder.Property(u => u.BusinessId)
            .IsRequired();

        builder.Property(u => u.StartDateTime)
            .IsRequired();

        builder.Property(u => u.EndDateTime)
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
}
