using System.Data.Common;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BookFlow.Api.Tests.Integration;

public sealed class AvailabilityTestFactory : BookFlowAuthTestFactory, IAsyncLifetime
{
    public AvailabilityCommands Commands { get; } = new();
    public DateTime ReferenceUtc { get; } = new(2030, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<BookFlowDbContext>>();
            services.AddDbContext<BookFlowDbContext>(options => options.UseSqlServer(ConnectionString).AddInterceptors(Commands));
            services.AddSingleton<TimeProvider>(new FixedClock(ReferenceUtc));
        });
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BookFlowDbContext>().Database.MigrateAsync();
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc);
    }
}

public sealed class AvailabilityCommands : DbCommandInterceptor
{
    public Func<DbCommand, Task>? BeforeReader { get; set; }
    public Action<DbCommand>? AfterReader { get; set; }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (BeforeReader != null)
            await BeforeReader(command);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result, CancellationToken cancellationToken = default)
    {
        try
        {
            AfterReader?.Invoke(command);
        }
        catch
        {
            result.Dispose();
            throw;
        }
        return ValueTask.FromResult(result);
    }
}
