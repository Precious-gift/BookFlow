using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class WorkingPeriodConfiguration : IEntityTypeConfiguration<WorkingPeriod>
{
    public void Configure(EntityTypeBuilder<WorkingPeriod> builder)
    {
        builder.ToTable("WorkingPeriods");

        builder.HasKey(w => w.Id);

        builder.Property(w => w.BusinessId)
            .IsRequired();

        builder.Property(w => w.DayOfWeek)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(w => w.StartTime)
            .IsRequired();

        builder.Property(w => w.EndTime)
            .IsRequired();

        builder.Property(w => w.EndsAtMidnight)
            .HasColumnType("bit")
            .IsRequired()
            .HasDefaultValue(false);

        builder.HasAlternateKey(w => new { w.Id, w.BusinessId });

        builder.HasOne(w => w.Business)
            .WithMany(b => b.WorkingPeriods)
            .HasForeignKey(w => w.BusinessId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
