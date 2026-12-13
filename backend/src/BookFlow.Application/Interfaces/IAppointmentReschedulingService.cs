using BookFlow.Application.Models.Appointments;

namespace BookFlow.Application.Interfaces;

public interface IAppointmentReschedulingService
{
    // Null means the business is inactive; this advisory read is forbidden in that state.
    Task<BookFlow.Application.Models.PublicBooking.PublicAvailabilityResponse?> GetAvailabilityAsync(
        Guid businessId, Guid id, string? startDate, string? endDate, CancellationToken cancellationToken);

    Task<VersionedAppointment> RescheduleAsync(Guid businessId, Guid id, RescheduleAppointmentRequest request,
        byte[] rowVersion, CancellationToken cancellationToken);
}
