namespace BookFlow.Application.Interfaces;

/// <summary>
/// Defines the contract for initial platform administrator and system role provisioning.
/// </summary>
public interface IAdminSeeder
{
    /// <summary>
    /// Executes concurrent-safe administrator startup provisioning and role seeding.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SeedAsync(CancellationToken cancellationToken = default);
}
