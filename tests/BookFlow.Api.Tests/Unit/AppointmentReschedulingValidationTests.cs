using BookFlow.Api.Controllers;
using BookFlow.Application.Models.Appointments;
using BookFlow.Application.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

namespace BookFlow.Api.Tests.Unit;

public class AppointmentReschedulingValidationTests
{
    [Theory]
    [InlineData("2030-06-16T09:00:00Z", true)]
    [InlineData("2030-06-16T09:00:00.1234567Z", true)]
    [InlineData("2030-06-16T09:00:00.12345678Z", false)]
    [InlineData("2030-06-16T09:00:00+00:00", false)]
    [InlineData("2030-06-16T09:00:00Z ", false)]
    [InlineData(null, false)]
    public void StrictUtc(string? input, bool valid)
    {
        Assert.Equal(valid, UtcTimestamp.TryParse(input, out var time));
        if (valid) Assert.Equal(DateTimeKind.Utc, time.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"0x000000000000000a\"")]
    [InlineData("\"0x0000000000000001\", \"0x0000000000000002\"")]
    public async Task MalformedHeadersNeverReachService(string header)
    {
        var controller = new AppointmentsController(null!, null!, null!, null!, null!) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["If-Match"] = new StringValues(header);
        var result = await controller.Reschedule(Guid.NewGuid(), new RescheduleAppointmentRequest("2030-06-16T09:00:00Z"), default);
        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}
