using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.Appointments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateAppointmentStatusRequest(string? Status);
public sealed record AppointmentDetailsCustomer(Guid Id, string Name, string NormalizedPhone, bool IsPhoneValid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Email);
public sealed record AppointmentDetailsResponse(Guid Id, string ReferenceCode, string Status, DateTime StartTimeUtc,
    DateTime EndTimeUtc, string ServiceNameSnapshot, decimal ServicePriceSnapshot, int ServiceDurationSnapshot,
    AppointmentDetailsCustomer Customer);
public sealed record VersionedAppointment(AppointmentDetailsResponse Appointment, byte[] RowVersion);
