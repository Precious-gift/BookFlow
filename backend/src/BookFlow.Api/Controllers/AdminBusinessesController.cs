using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Exceptions;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BookFlow.Api.Controllers;

[ApiController]
[Route("api/v1/admin/businesses")]
[Authorize(Roles = AuthService.AdminRole)]
public sealed class AdminBusinessesController(IAdminBusinessDirectory directory, IOptions<JsonOptions> json) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        WithVersion(await directory.GetAsync(id, cancellationToken));

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> UpdateStatus(Guid id, UpdateBusinessStatusRequest request, CancellationToken cancellationToken)
    {
        if (!Request.Headers.TryGetValue("If-Match", out var header))
            return Problem(statusCode: 428, title: "Precondition Required", detail: "Supply the ETag from business details.");
        var tag = header.Count == 1 ? header[0] : null;
        if (tag is not { Length: 66 } || tag[0] != '"' || tag[^1] != '"' || !tag.AsSpan(1, 64).ToString().All(char.IsAsciiHexDigitUpper))
            return Problem(statusCode: 400, title: "Bad Request", detail: "If-Match requires one exact strong business ETag.");
        if (request.IsActive is null)
            return Problem(statusCode: 400, title: "Bad Request", detail: "isActive is required.");
        try
        {
            var current = await directory.GetAsync(id, cancellationToken);
            if (!string.Equals(tag, FormatVersion(current), StringComparison.Ordinal)) throw new BusinessChangedException();
            return WithVersion(await directory.UpdateStatusAsync(current, request.IsActive.Value, cancellationToken));
        }
        catch (BusinessChangedException ex) { return Problem(statusCode: 412, title: "Precondition Failed", detail: ex.Message); }
    }

    private IActionResult WithVersion(VersionedAdminBusiness result)
    {
        Response.Headers.ETag = FormatVersion(result);
        Response.Headers.CacheControl = "no-store";
        return Ok(result.Business);
    }

    private string FormatVersion(VersionedAdminBusiness result)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(result.RowVersion);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(result.Business, json.Value.JsonSerializerOptions));
        return $"\"{Convert.ToHexString(hash.GetHashAndReset())}\"";
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? searchTerm, [FromQuery] string? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize < 1 || pageSize > 100)
            return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid pagination values.");
        searchTerm = searchTerm?.Trim();
        if (searchTerm?.Length > 256)
            return Problem(statusCode: 400, title: "Bad Request", detail: "Search must not exceed 256 characters.");
        bool? active = null;
        if (Request.Query.ContainsKey("status"))
        {
            status = status?.Trim();
            if (string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase)) active = true;
            else if (string.Equals(status, "Inactive", StringComparison.OrdinalIgnoreCase)) active = false;
            else return Problem(statusCode: 400, title: "Bad Request", detail: "Status must be Active or Inactive.");
        }
        var result = await directory.ListAsync(searchTerm, active, page, pageSize, cancellationToken);
        var body = JsonSerializer.SerializeToUtf8Bytes(result, json.Value.JsonSerializerOptions);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var filters = JsonSerializer.Serialize(new { Search = string.IsNullOrEmpty(searchTerm) ? "" : searchTerm.ToUpperInvariant(), Status = active, Page = page, PageSize = pageSize });
        hash.AppendData(Encoding.UTF8.GetBytes(filters + "\n"));
        hash.AppendData(body);
        Response.Headers.ETag = $"\"{Convert.ToHexString(hash.GetHashAndReset())}\"";
        Response.Headers.CacheControl = "no-store";
        return File(body, "application/json; charset=utf-8");
    }
}
