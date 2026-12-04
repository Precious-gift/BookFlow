using BookFlow.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BookFlow.Infrastructure.Identity;

/// <summary>
/// Hosted service that executes administrator startup provisioning before the web API starts accepting requests.
/// </summary>
public class AdminStartupProvisioningHostedService : IHostedService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<AdminStartupProvisioningHostedService> _logger;

    public AdminStartupProvisioningHostedService(
        IServiceProvider serviceProvider,
        ILogger<AdminStartupProvisioningHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Executing administrator startup provisioning...");
        using var scope = _serviceProvider.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();
        await seeder.SeedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
