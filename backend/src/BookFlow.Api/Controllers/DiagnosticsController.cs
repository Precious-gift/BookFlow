using System.ComponentModel.DataAnnotations;
using BookFlow.Api.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[ApiController]
[DevelopmentOnly]
[IgnoreAntiforgeryToken]
[Route("api/v1/diagnostics-controller")]
public class DiagnosticsController : ControllerBase
{
    [HttpPost("validate")]
    public IActionResult Validate([FromBody] DiagnosticValidationDto dto)
    {
        return Ok(dto);
    }
}

public class DiagnosticValidationDto
{
    [Required(ErrorMessage = "Customer name is required.")]
    public string CustomerName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email address is required.")]
    [EmailAddress(ErrorMessage = "Valid email is required.")]
    public string CustomerEmail { get; set; } = string.Empty;

    public NestedCustomerInfo? CustomerDetails { get; set; }
}

public class NestedCustomerInfo
{
    [Required(ErrorMessage = "Phone is required.")]
    public string PhoneNumber { get; set; } = string.Empty;
}
