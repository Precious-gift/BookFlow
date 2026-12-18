namespace BookFlow.Application.Interfaces;

public sealed record AdminMetricsResponse(int TotalRegisteredBusinesses, int ActiveBusinesses, int TotalCustomers, int TotalAppointments);

public interface IAdminMetrics
{
    Task<AdminMetricsResponse> GetAsync(CancellationToken cancellationToken);
}
