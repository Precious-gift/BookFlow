using BookFlow.Application.Models.Appointments;

namespace BookFlow.Application.Interfaces;

public interface IAppointmentDetailsService
{
    Task<VersionedAppointment> GetAsync(Guid businessId, Guid id, CancellationToken cancellationToken);
    Task<VersionedAppointment> UpdateStatusAsync(Guid businessId, Guid id, UpdateAppointmentStatusRequest request,
        byte[] rowVersion, CancellationToken cancellationToken);
}
