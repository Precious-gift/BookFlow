using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Appointments;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AppointmentDetailsService(BookFlowDbContext db) : IAppointmentDetailsService
{
    public async Task<VersionedAppointment> GetAsync(Guid businessId, Guid id, CancellationToken cancellationToken)
    {
        // Select only contract fields: never load the Customer entity or its private notes.
        var row = await db.Appointments.AsNoTracking().Where(a => a.Id == id && a.BusinessId == businessId)
            .Select(a => new { a.Id, a.ReferenceCode, a.Status, a.StartTime, a.EndTime, a.ServiceNameSnapshot,
                a.ServicePriceSnapshot, a.ServiceDurationSnapshot, a.RowVersion,
                Customer = new AppointmentDetailsCustomer(a.Customer.Id, a.Customer.Name, a.Customer.NormalizedPhone,
                    a.Customer.IsPhoneValid, a.Customer.Email) }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Appointment not found.");
        return new(new(row.Id, row.ReferenceCode, row.Status.ToString(), DateTime.SpecifyKind(row.StartTime, DateTimeKind.Utc),
            DateTime.SpecifyKind(row.EndTime, DateTimeKind.Utc), row.ServiceNameSnapshot, row.ServicePriceSnapshot,
            row.ServiceDurationSnapshot, row.Customer), row.RowVersion);
    }

    public async Task<VersionedAppointment> UpdateStatusAsync(Guid businessId, Guid id, UpdateAppointmentStatusRequest request,
        byte[] rowVersion, CancellationToken cancellationToken)
    {
        var current = await GetAsync(businessId, id, cancellationToken);
        if (!current.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new AppointmentChangedException();
        // Named contract values only: numeric strings and combined enum values are unsupported.
        if (!Enum.GetNames<AppointmentStatus>().Contains(request.Status, StringComparer.Ordinal) ||
            !Enum.TryParse<AppointmentStatus>(request.Status, out var next) ||
            !AppointmentLifecycle.CanTransition(Enum.Parse<AppointmentStatus>(current.Appointment.Status), next))
            throw new ValidationException("Unsupported appointment status transition.");
        if (current.Appointment.Status == request.Status) return current;

        var appointment = new Appointment { Id = id, BusinessId = businessId, Status = next, RowVersion = rowVersion };
        var entry = db.Attach(appointment);
        entry.Property(a => a.Status).IsModified = true;
        entry.Property(a => a.RowVersion).OriginalValue = rowVersion;
        try
        {
            // EF's UPDATE checks the original RowVersion and returns OUTPUT INSERTED.RowVersion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new AppointmentChangedException(ex);
        }
        return new(current.Appointment with { Status = next.ToString() }, appointment.RowVersion);
    }
}
