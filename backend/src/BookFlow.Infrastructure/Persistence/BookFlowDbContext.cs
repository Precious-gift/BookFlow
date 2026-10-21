using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Persistence;

public class BookFlowDbContext : IdentityDbContext<ApplicationUser>
{
    public BookFlowDbContext(DbContextOptions<BookFlowDbContext> options) : base(options)
    {
    }

    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<WorkingPeriod> WorkingPeriods => Set<WorkingPeriod>();
    public DbSet<UnavailablePeriod> UnavailablePeriods => Set<UnavailablePeriod>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BookFlowDbContext).Assembly);
    }
}
