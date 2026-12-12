using System.Collections.Concurrent;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace BookFlow.Api.Tests.Integration;

public sealed class BookingCreationTestFactory : BookFlowAuthTestFactory, IAsyncLifetime
{
    public AvailabilityCommands Commands { get; } = new();
    public TestReferences References { get; } = new();
    public BookingDiagnostics Diagnostics { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<BookFlowDbContext>>();
            services.AddDbContext<BookFlowDbContext>(o => o.UseSqlServer(ConnectionString).AddInterceptors(Commands, Diagnostics)
                .LogTo(message => Diagnostics.Errors.Add(message),
                    [RelationalEventId.CommandError, CoreEventId.QueryIterationFailed], LogLevel.Error));
            services.AddSingleton<TimeProvider>(new Clock());
            services.AddSingleton<IBookingReferenceGenerator>(References);
        });
    }
    async Task IAsyncLifetime.InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BookFlowDbContext>().Database.MigrateAsync();
    }
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);
    }
    public sealed class TestReferences : IBookingReferenceGenerator
    {
        public ConcurrentQueue<string> Values { get; } = new();
        public string Generate() => Values.TryDequeue(out var value) ? value : new BookingReferenceGenerator().Generate();
    }

    public sealed class BookingDiagnostics : DbCommandInterceptor
    {
        public ConcurrentBag<Guid> AttemptContexts { get; } = new();
        public ConcurrentBag<int> SqlFailures { get; } = new();
        public ConcurrentBag<string> Errors { get; } = new();
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) AttemptContexts.Add(eventData.Context!.ContextId.InstanceId);
            return ValueTask.FromResult(result);
        }
        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            if (eventData.Exception is SqlException sql) SqlFailures.Add(sql.Number);
            return Task.CompletedTask;
        }
    }
}
