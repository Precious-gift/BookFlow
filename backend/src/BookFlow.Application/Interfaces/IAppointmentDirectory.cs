using BookFlow.Application.Models.Appointments;

namespace BookFlow.Application.Interfaces;

public interface IAppointmentDirectory
{
    Task<AppointmentDirectoryResult> ListAsync(Guid businessId, AppointmentDirectoryRequest request, CancellationToken cancellationToken);
}
