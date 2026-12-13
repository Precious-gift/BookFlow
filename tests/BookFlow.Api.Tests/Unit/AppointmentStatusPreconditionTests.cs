using BookFlow.Api.Controllers;
using BookFlow.Application.Models.Appointments;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

namespace BookFlow.Api.Tests.Unit;

public class AppointmentStatusPreconditionTests
{
    [Fact]
    public async Task PresentEmptyHeaderIsMalformed()
    {
        // HttpClient/TestServer drops an empty header during transport; exercise the API boundary directly.
        var controller = new AppointmentsController(null!, null!, null!, null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers["If-Match"] = new StringValues("");
        var result = await controller.UpdateStatus(Guid.NewGuid(), new UpdateAppointmentStatusRequest("Confirmed"), default);
        Assert.Equal(400, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}
