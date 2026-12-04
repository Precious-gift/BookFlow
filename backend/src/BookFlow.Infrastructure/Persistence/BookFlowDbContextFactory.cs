using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BookFlow.Infrastructure.Persistence;

public class BookFlowDbContextFactory : IDesignTimeDbContextFactory<BookFlowDbContext>
{
    public BookFlowDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Server=DESKTOP-JUREQM4\\SQLEXPRESS;Database=BookFlowDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

        var optionsBuilder = new DbContextOptionsBuilder<BookFlowDbContext>();
        optionsBuilder.UseSqlServer(connectionString);

        return new BookFlowDbContext(optionsBuilder.Options);
    }
}
