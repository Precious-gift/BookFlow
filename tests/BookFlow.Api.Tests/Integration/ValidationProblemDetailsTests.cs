using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BookFlow.Api.Tests.Integration;

public class ValidationProblemDetailsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ValidationProblemDetailsTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task ValidationFailure_Returns400BadRequest_WithCamelCaseKeys()
    {
        // Act: send empty payload to trigger validation on CustomerName and CustomerEmail
        var response = await _client.PostAsJsonAsync("/api/v1/diagnostics-controller/validate", new
        {
            CustomerName = "",
            CustomerEmail = "invalid-email"
        });

        // Assert Status Code
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // Assert Content-Type is application/problem+json
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var content = await response.Content.ReadAsStringAsync();

        // Parse as ValidationProblemDetails
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("One or more validation errors occurred.", problem.Title);

        // Verify camelCase field keys
        Assert.True(problem.Errors.ContainsKey("customerName"), "Expected camelCase key 'customerName'");
        Assert.False(problem.Errors.ContainsKey("CustomerName"), "Did not expect PascalCase key 'CustomerName'");

        Assert.True(problem.Errors.ContainsKey("customerEmail"), "Expected camelCase key 'customerEmail'");
        Assert.False(problem.Errors.ContainsKey("CustomerEmail"), "Did not expect PascalCase key 'CustomerEmail'");

        Assert.True(problem.Extensions.ContainsKey("traceId"));
    }

    [Fact]
    public async Task NestedValidationFailure_ReturnsCamelCaseNestedKeys()
    {
        // Act: send valid name/email but invalid nested phone number
        var response = await _client.PostAsJsonAsync("/api/v1/diagnostics-controller/validate", new
        {
            CustomerName = "Valid Customer",
            CustomerEmail = "valid@example.com",
            CustomerDetails = new
            {
                PhoneNumber = ""
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        // Verify nested path is camelCase: customerDetails.phoneNumber
        Assert.True(
            problem.Errors.ContainsKey("customerDetails.phoneNumber"),
            $"Expected camelCase key 'customerDetails.phoneNumber'. Actual keys: {string.Join(", ", problem.Errors.Keys)}");
    }

    [Fact]
    public async Task ThrownValidationException_Returns400_WithCamelCaseKeys()
    {
        var response = await _client.GetAsync("/api/v1/diagnostics/validation-exception");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("customerName"));
        Assert.False(problem.Errors.ContainsKey("CustomerName"));
        Assert.True(problem.Errors.ContainsKey("customer.phoneNumber"));
        Assert.False(problem.Errors.ContainsKey("Customer.PhoneNumber"));
    }
}
