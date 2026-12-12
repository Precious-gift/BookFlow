using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.PublicBooking;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateBookingRequest(Guid ServiceId, string? StartTimeUtc, string? CustomerName,
    string? CustomerPhone, string? CustomerEmail = null, string? CustomerPhoneRegion = null);

public sealed record BookingResponse(string ReferenceCode, string Status, DateTime StartTimeUtc,
    DateTime EndTimeUtc, string ServiceNameSnapshot, decimal ServicePriceSnapshot);
