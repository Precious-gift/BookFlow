using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookFlow.Api.Formatting;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Appointments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BookFlow.Api.Controllers;

[Route("api/v1/appointments")]
public sealed class AppointmentsController(IAppointmentDirectory directory, ITenantContext tenant, IOptions<JsonOptions> json,
    IAppointmentDetailsService details, IAppointmentReschedulingService rescheduling) : OwnerControllerBase
{
    [HttpGet("{id:guid}/reschedule-availability")]
    public async Task<IActionResult> RescheduleAvailability(Guid id, [FromQuery] string? startDate,
        [FromQuery] string? endDate, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        var result = await rescheduling.GetAvailabilityAsync(tenant.BusinessId, id, startDate, endDate, cancellationToken);
        if (result is null) return Problem(statusCode: 403, title: "Forbidden", detail: "Business is deactivated.");
        Response.Headers.CacheControl = "no-store";
        return Ok(result);
    }

    [HttpPut("{id:guid}/reschedule")]
    public async Task<IActionResult> Reschedule(Guid id, RescheduleAppointmentRequest request, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        if (!Request.Headers.TryGetValue("If-Match", out var header))
            return Problem(statusCode: 428, title: "Precondition Required", detail: "Supply the ETag from appointment details.");
        var version = header.Count == 1 ? AvailabilityETag.Parse(header[0]) : null;
        if (version is null)
            return Problem(statusCode: 400, title: "Bad Request", detail: "If-Match requires one exact strong appointment ETag.");
        try
        {
            return WithVersion(await rescheduling.RescheduleAsync(tenant.BusinessId, id, request, version, cancellationToken));
        }
        catch (AppointmentChangedException ex)
        {
            return Problem(statusCode: 412, title: "Precondition Failed", detail: ex.Message);
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        return WithVersion(await details.GetAsync(tenant.BusinessId, id, cancellationToken));
    }

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, UpdateAppointmentStatusRequest request, CancellationToken cancellationToken)
    {
        if (HasTenantQuery()) return BadTenantQuery();
        if (!Request.Headers.TryGetValue("If-Match", out var header))
            return Problem(statusCode: 428, title: "Precondition Required", detail: "Supply the ETag from appointment details.");
        var version = header.Count == 1 ? AvailabilityETag.Parse(header[0]) : null;
        if (version is null)
            return Problem(statusCode: 400, title: "Bad Request", detail: "If-Match requires one exact strong appointment ETag.");
        try
        {
            return WithVersion(await details.UpdateStatusAsync(tenant.BusinessId, id, request, version, cancellationToken));
        }
        catch (AppointmentChangedException ex)
        {
            return Problem(statusCode: 412, title: "Precondition Failed", detail: ex.Message);
        }
    }

    private IActionResult WithVersion(VersionedAppointment result)
    {
        Response.Headers.ETag = AvailabilityETag.Format(result.RowVersion);
        return Ok(result.Appointment);
    }

    private bool HasTenantQuery() => Request.Query.Keys.Any(k =>
        string.Equals(k, "tenantId", StringComparison.OrdinalIgnoreCase) || string.Equals(k, "ownerId", StringComparison.OrdinalIgnoreCase));
    private IActionResult BadTenantQuery() => Problem(statusCode: 400, title: "Bad Request", detail: "Client-supplied tenant identifiers are prohibited.");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? startDate, [FromQuery] string? endDate,
        [FromQuery] string[] status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (Request.Query.Keys.Any(k => string.Equals(k, "tenantId", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(k, "ownerId", StringComparison.OrdinalIgnoreCase)))
            return Problem(statusCode: 400, title: "Bad Request", detail: "Client-supplied tenant identifiers are prohibited.");
        // Model binding turns empty strings into null; a supplied empty date is invalid.
        if (Request.Query.ContainsKey("startDate") && startDate is null) startDate = "";
        if (Request.Query.ContainsKey("endDate") && endDate is null) endDate = "";
        var result = await directory.ListAsync(tenant.BusinessId, new(startDate, endDate, status, page, pageSize), cancellationToken);
        var body = JsonSerializer.SerializeToUtf8Bytes(result.Response, json.Value.JsonSerializerOptions);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(result.NormalizedFilters + "\n"));
        hash.AppendData(body);
        Response.Headers.ETag = $"\"{Convert.ToHexString(hash.GetHashAndReset())}\"";
        return File(body, "application/json; charset=utf-8");
    }
}
