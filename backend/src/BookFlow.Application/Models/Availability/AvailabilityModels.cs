using System.Text.Json;
using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.Availability;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UpdateAvailabilityRequest
{
    private WorkingPeriodRequest?[]? _workingPeriods;
    private UnavailablePeriodRequest?[]? _unavailablePeriods;

    public WorkingPeriodRequest?[]? WorkingPeriods
    {
        get => _workingPeriods;
        init => _workingPeriods = value ?? throw new JsonException("Supply an array for workingPeriods.");
    }

    public UnavailablePeriodRequest?[]? UnavailablePeriods
    {
        get => _unavailablePeriods;
        init => _unavailablePeriods = value ?? throw new JsonException("Supply an array for unavailablePeriods.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkingPeriodRequest(Guid? Id, DayOfWeek? DayOfWeek, TimeOnly? StartTime, TimeOnly? EndTime, bool EndsAtMidnight = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UnavailablePeriodRequest(Guid? Id, string? StartDateTime, string? EndDateTime, string? Reason);

public sealed record WorkingPeriodResponse(Guid Id, DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime, bool EndsAtMidnight);
public sealed record UnavailablePeriodResponse(Guid Id, DateTime StartDateTime, DateTime EndDateTime, string? Reason);
public sealed record AvailabilityResponse(WorkingPeriodResponse[] WorkingPeriods, UnavailablePeriodResponse[] UnavailablePeriods);
public sealed record VersionedAvailability(AvailabilityResponse Schedule, byte[] RowVersion);
