namespace BookFlow.Application.Interfaces;

public sealed record DashboardMetricsResponse(int TodayAppointments, int UpcomingAppointments, int TotalCustomers, int CompletedAppointments);

public interface IDashboardMetrics
{
    Task<DashboardMetricsResponse> GetAsync(Guid businessId, CancellationToken cancellationToken);
}
