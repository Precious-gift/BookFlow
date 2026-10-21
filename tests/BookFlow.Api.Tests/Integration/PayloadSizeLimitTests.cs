using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BookFlow.Api.Tests.Integration;

public class PayloadSizeLimitTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public PayloadSizeLimitTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task PostJsonPayload_Exceeding1MB_Returns413PayloadTooLarge_WithRFC7807ProblemDetails()
    {
        // 1 MB = 1,048,576 bytes. Create a JSON payload of 1,048,576 + 2048 bytes
        var oversizedPayload = new string('A', 1024 * 1024 + 2048);
        var json = JsonSerializer.Serialize(new { data = oversizedPayload });
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        // Act
        var response = await _client.PostAsync("/api/v1/diagnostics/echo-payload", content);

        // Assert Status Code 413
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);

        // Assert Content-Type application/problem+json
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        // Assert RFC 7807 body
        var responseBody = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(responseBody, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(413, problem.Status);
        Assert.Equal("Payload Too Large", problem.Title);
        Assert.Contains("1 MB", problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.14", problem.Type);
        Assert.Equal("/api/v1/diagnostics/echo-payload", problem.Instance);
        Assert.True(problem.Extensions.ContainsKey("traceId"));
    }

    [Fact]
    public async Task PutJsonPayload_Exceeding1MB_Returns413PayloadTooLarge()
    {
        var oversizedPayload = new string('B', 1024 * 1024 + 1024);
        var json = JsonSerializer.Serialize(new { data = oversizedPayload });
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _client.PutAsync("/api/v1/diagnostics/echo-payload-put", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PostJsonPayload_Within1MB_Returns200OK()
    {
        var validPayload = new string('C', 100 * 1024); // 100 KB
        var json = JsonSerializer.Serialize(new { data = validPayload });
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/v1/diagnostics/echo-payload", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StreamingChunkedPayload_Exceeding1MB_ThrowsAndReturns413()
    {
        // Custom HttpContent that streams chunks without setting Content-Length upfront
        var oversizedStreamContent = new ChunkedOversizedContent(1024 * 1024 + 4096);

        var response = await _client.PostAsync("/api/v1/diagnostics/echo-payload", oversizedStreamContent);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private class ChunkedOversizedContent : HttpContent
    {
        private readonly int _totalBytes;

        public ChunkedOversizedContent(int totalBytes)
        {
            _totalBytes = totalBytes;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = new byte[8192];
            Array.Fill(chunk, (byte)'X');
            var written = 0;
            while (written < _totalBytes)
            {
                var toWrite = Math.Min(chunk.Length, _totalBytes - written);
                await stream.WriteAsync(chunk.AsMemory(0, toWrite));
                written += toWrite;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            // Return false so Content-Length header is not sent (forces chunked/streaming read)
            length = 0;
            return false;
        }
    }
}
