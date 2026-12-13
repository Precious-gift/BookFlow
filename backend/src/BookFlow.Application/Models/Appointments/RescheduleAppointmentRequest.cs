using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.Appointments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RescheduleAppointmentRequest(string? StartTimeUtc);
