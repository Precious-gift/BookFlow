using BookFlow.Application.Exceptions;
using BookFlow.Application.Models.Appointments;
using BookFlow.Domain.Enums;

namespace BookFlow.Api.Tests.Unit;

public class AppointmentDirectoryFilterTests
{
    [Fact]
    public void DefaultMonthUsesSuppliedLocalDateIncludingLeapYear()
    {
        var filter = AppointmentDirectoryFilter.Parse(new(null, null, [], 1, 50), new DateOnly(2024, 2, 29));
        Assert.Equal(new DateOnly(2024, 2, 1), filter.Start);
        Assert.Equal(new DateOnly(2024, 2, 29), filter.End);
    }

    [Fact]
    public void NormalizationDeduplicatesAndOrdersStatuses()
    {
        var filter = AppointmentDirectoryFilter.Parse(new("2024-01-01", "2024-12-31", ["confirmed", "Pending", "pending"], 1, 100), DateOnly.MinValue);
        Assert.Equal(new[] { AppointmentStatus.Pending, AppointmentStatus.Confirmed }, filter.Status);
        Assert.Throws<ValidationException>(() => AppointmentDirectoryFilter.Parse(new("2024-01-01", "2025-01-01", [], 1, 50), DateOnly.MinValue));
    }
}
