using System.Globalization;
using BookFlow.Application.Exceptions;
using BookFlow.Domain.Enums;

namespace BookFlow.Application.Models.Appointments;

public sealed record AppointmentDirectoryRequest(string? StartDate, string? EndDate, string[] Status, int Page, int PageSize);
public sealed record AppointmentDirectoryCustomer(Guid Id, string Name, string NormalizedPhone, bool IsPhoneValid);
public sealed record AppointmentDirectoryItem(Guid Id, string ReferenceCode, string Status, DateTime StartTimeUtc,
    DateTime EndTimeUtc, string ServiceNameSnapshot, decimal ServicePriceSnapshot, AppointmentDirectoryCustomer Customer);
public sealed record AppointmentDirectoryResponse(IReadOnlyList<AppointmentDirectoryItem> Items, int TotalCount, int Page, int PageSize);
public sealed record AppointmentDirectoryResult(AppointmentDirectoryResponse Response, string NormalizedFilters);

public sealed record AppointmentDirectoryFilter(DateOnly Start, DateOnly End, AppointmentStatus[] Status, int Page, int PageSize)
{
    public static AppointmentDirectoryFilter Parse(AppointmentDirectoryRequest request, DateOnly today)
    {
        static ValidationException Invalid(string key, string message) => new(new Dictionary<string, string[]> { [key] = [message] });
        DateOnly start, end;
        if (request.StartDate is null && request.EndDate is null)
        {
            start = new DateOnly(today.Year, today.Month, 1);
            end = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        }
        else if (!DateOnly.TryParseExact(request.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) ||
                 !DateOnly.TryParseExact(request.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
            throw Invalid("startDate", "Supply both dates in YYYY-MM-DD format.");
        if (end < start || end.DayNumber - start.DayNumber + 1 > 366)
            throw Invalid("endDate", "The inclusive date range must be ordered and at most 366 days.");
        if (request.Page < 1 || request.PageSize < 1 || request.PageSize > 100)
            throw Invalid("page", "Page must be positive and pageSize must be between 1 and 100.");
        var statuses = new HashSet<AppointmentStatus>();
        foreach (var value in request.Status)
        {
            if (!Enum.TryParse<AppointmentStatus>(value, true, out var status) ||
                !Enum.IsDefined(status) || !Enum.GetNames<AppointmentStatus>().Contains(value, StringComparer.OrdinalIgnoreCase))
                throw Invalid("status", "Unsupported appointment status.");
            statuses.Add(status);
        }
        return new(start, end, statuses.Order().ToArray(), request.Page, request.PageSize);
    }

    public string Normalized => $"{Start:yyyy-MM-dd}|{End:yyyy-MM-dd}|{string.Join(',', Status)}|{Page}|{PageSize}";
}
