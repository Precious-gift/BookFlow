using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookFlow.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(u => u.Id)
            .HasMaxLength(450);

        builder.Property(u => u.Email)
            .HasMaxLength(256);

        builder.HasOne(u => u.Business)
            .WithOne()
            .HasForeignKey<Business>(b => b.OwnerId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);
    }
}
