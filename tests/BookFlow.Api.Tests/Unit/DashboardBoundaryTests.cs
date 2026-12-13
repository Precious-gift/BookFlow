using BookFlow.Infrastructure.Services;

namespace BookFlow.Api.Tests.Unit;

public class DashboardBoundaryTests
{
    [Theory]
    [InlineData("UTC", "2024-02-29", "2024-02-29T00:00:00Z", "2024-03-01T00:00:00Z")]
    [InlineData("Asia/Kathmandu", "2024-02-29", "2024-02-28T18:15:00Z", "2024-02-29T18:15:00Z")]
    [InlineData("America/Los_Angeles", "2024-01-01", "2024-01-01T08:00:00Z", "2024-01-02T08:00:00Z")]
    [InlineData("America/New_York", "2024-03-10", "2024-03-10T05:00:00Z", "2024-03-11T04:00:00Z")]
    [InlineData("America/New_York", "2024-11-03", "2024-11-03T04:00:00Z", "2024-11-04T05:00:00Z")]
    public void LocalDayBoundaries(string zoneId, string dateText, string start, string end)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var day = DateOnly.Parse(dateText);
        Assert.Equal(DateTime.Parse(start, null, System.Globalization.DateTimeStyles.AdjustToUniversal), LocalDateBoundary.ToUtc(day, zone));
        Assert.Equal(DateTime.Parse(end, null, System.Globalization.DateTimeStyles.AdjustToUniversal), LocalDateBoundary.ToUtc(day.AddDays(1), zone));
    }
}
