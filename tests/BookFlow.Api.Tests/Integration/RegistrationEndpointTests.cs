using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.RateLimiting;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class FailOnBusinessSavingInterceptor : SaveChangesInterceptor
{
    public bool ShouldFail { get; set; }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (ShouldFail && eventData.Context?.ChangeTracker.Entries<Business>().Any() == true)
        {
            throw new InvalidOperationException("Simulated database failure during Business creation.");
        }
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (ShouldFail && eventData.Context?.ChangeTracker.Entries<Business>().Any() == true)
        {
            throw new InvalidOperationException("Simulated database failure during Business creation.");
        }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

public class BookFlowRelationalTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_Test_Reg_{Guid.NewGuid():N}";
    public string ConnectionString => $"Server=(localdb)\\mssqllocaldb;Database={_dbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

    public FailOnBusinessSavingInterceptor FailureInterceptor { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString
            });
        });

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();

            // Replace existing DbContextOptions with one using the dedicated LocalDB database and failure interceptor
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<BookFlowDbContext>));
            if (descriptor != null)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<BookFlowDbContext>((_, options) =>
            {
                options.UseSqlServer(ConnectionString);
                options.AddInterceptors(FailureInterceptor);
            });
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        await dbContext.Database.EnsureCreatedAsync();
    }

    public new async Task DisposeAsync()
    {
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        await dbContext.Database.EnsureDeletedAsync();
        await base.DisposeAsync();
    }
}

public class RegistrationEndpointTests : IClassFixture<BookFlowRelationalTestFactory>
{
    private readonly BookFlowRelationalTestFactory _factory;
    private readonly HttpClient _client;

    public RegistrationEndpointTests(BookFlowRelationalTestFactory factory)
    {
        _factory = factory;
        _client = CreateClientWithUniqueIp();
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.50.{octet3}.{octet4}");
        return client;
    }

    private static int _ipCounter = 1;


    [Fact]
    public async Task ValidRegistration_CreatesUserAndBusinessAtomically_AndAssignsOwnerRole()
    {
        // Arrange
        var email = $"valid_{Guid.NewGuid():N}@example.com";
        var request = new RegisterRequest
        {
            Email = email,
            Password = "SecurePassword123!",
            BusinessName = "Acme Barber"
        };

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", request);

        // Assert HTTP response: 201 Created with empty body
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.True(string.IsNullOrEmpty(responseBody) || responseBody == "{}");

        // Assert Database State
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal(email, user.Email);
        Assert.NotNull(user.PasswordHash);
        Assert.NotEqual("SecurePassword123!", user.PasswordHash);

        var isOwner = await userManager.IsInRoleAsync(user, AuthService.OwnerRole);
        Assert.True(isOwner, "User must be assigned the 'Owner' role.");

        var business = await dbContext.Businesses.FirstOrDefaultAsync(b => b.OwnerId == user.Id);
        Assert.NotNull(business);
        Assert.Equal("Acme Barber", business.Name);
        Assert.Equal("acme-barber", business.Slug);
        Assert.Equal("UTC", business.TimeZoneId);
        Assert.Equal("USD", business.CurrencyCode);
        Assert.Equal("$", business.CurrencySymbol);
        Assert.True(business.IsActive);
    }

    [Fact]
    public async Task DuplicateEmail_Returns400ProblemDetails_WithCamelCaseKey_AndCreatesNoDuplicates()
    {
        // Arrange
        var email = $"dupe_{Guid.NewGuid():N}@example.com";
        var firstRequest = new RegisterRequest
        {
            Email = email,
            Password = "SecurePassword123!",
            BusinessName = "First Business"
        };

        var firstResponse = await _client.PostAsJsonAsync("/api/v1/auth/register", firstRequest);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        // Act: Attempt to register again with same email (different casing to verify case-insensitivity)
        var secondRequest = new RegisterRequest
        {
            Email = email.ToUpperInvariant(),
            Password = "SecurePassword123!",
            BusinessName = "Second Business"
        };

        var secondResponse = await _client.PostAsJsonAsync("/api/v1/auth/register", secondRequest);

        // Assert Status Code 400
        Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);
        Assert.NotNull(secondResponse.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", secondResponse.Content.Headers.ContentType.MediaType);

        // Parse RFC 7807 problem details
        var content = await secondResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("email"), "Expected camelCase key 'email'");
        Assert.False(problem.Errors.ContainsKey("Email"), "Did not expect PascalCase key 'Email'");

        // Verify in DB that only 1 user exists and second business was never created
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var userCount = await dbContext.Users.CountAsync(u => u.Email == email);
        Assert.Equal(1, userCount);

        var secondBusiness = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Name == "Second Business");
        Assert.Null(secondBusiness);
    }

    [Theory]
    [InlineData("not-an-email", "SecurePassword123!", "Valid Business", "email")]
    [InlineData("", "SecurePassword123!", "Valid Business", "email")]
    [InlineData("valid@example.com", "", "Valid Business", "password")]
    [InlineData("valid@example.com", "weak", "Valid Business", "password")]
    [InlineData("valid@example.com", "SecurePassword123!", "", "businessName")]
    public async Task InvalidInputs_Return400ValidationProblemDetails_WithCamelCaseKeys(
        string email,
        string password,
        string businessName,
        string expectedErrorKey)
    {
        var request = new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = businessName
        };

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.True(
            problem.Errors.ContainsKey(expectedErrorKey),
            $"Expected camelCase error key '{expectedErrorKey}'. Actual keys: {string.Join(", ", problem.Errors.Keys)}");
    }

    [Fact]
    public async Task BusinessNameExceeding100Chars_Returns400ValidationProblemDetails()
    {
        var request = new RegisterRequest
        {
            Email = $"longname_{Guid.NewGuid():N}@example.com",
            Password = "SecurePassword123!",
            BusinessName = new string('A', 101)
        };

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("businessName"));
    }

    [Fact]
    public async Task SlugCollision_AssignsUniqueIncrementedSlugs()
    {
        var sharedBusinessName = $"Collision Studio {Guid.NewGuid():N}";
        var baseSlug = SlugGenerator.GenerateBaseSlug(sharedBusinessName);

        var req1 = new RegisterRequest
        {
            Email = $"col1_{Guid.NewGuid():N}@example.com",
            Password = "SecurePassword123!",
            BusinessName = sharedBusinessName
        };
        var req2 = new RegisterRequest
        {
            Email = $"col2_{Guid.NewGuid():N}@example.com",
            Password = "SecurePassword123!",
            BusinessName = sharedBusinessName
        };
        var req3 = new RegisterRequest
        {
            Email = $"col3_{Guid.NewGuid():N}@example.com",
            Password = "SecurePassword123!",
            BusinessName = sharedBusinessName
        };

        var res1 = await _client.PostAsJsonAsync("/api/v1/auth/register", req1);
        var res2 = await _client.PostAsJsonAsync("/api/v1/auth/register", req2);
        var res3 = await _client.PostAsJsonAsync("/api/v1/auth/register", req3);

        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, res2.StatusCode);
        Assert.Equal(HttpStatusCode.Created, res3.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();

        var b1 = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Name == sharedBusinessName && b.Slug == baseSlug);
        var b2 = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Name == sharedBusinessName && b.Slug == $"{baseSlug}-1");
        var b3 = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Name == sharedBusinessName && b.Slug == $"{baseSlug}-2");

        Assert.NotNull(b1);
        Assert.NotNull(b2);
        Assert.NotNull(b3);
    }

    [Fact]
    public async Task AtomicRollback_WhenBusinessCreationFails_RollsBackUserCreation()
    {
        var email = $"rollback_{Guid.NewGuid():N}@example.com";
        var request = new RegisterRequest
        {
            Email = email,
            Password = "SecurePassword123!",
            BusinessName = "Failed Business"
        };

        // Enable simulated failure for Business insertion
        _factory.FailureInterceptor.ShouldFail = true;

        try
        {
            var response = await _client.PostAsJsonAsync("/api/v1/auth/register", request);

            // Should fail with 500 Internal Server Error
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

            // Verify in database: ASP.NET Users must NOT contain this user (atomic transaction rollback)
            using var scope = _factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();

            var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == email);
            Assert.Null(user);

            var business = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Name == "Failed Business");
            Assert.Null(business);
        }
        finally
        {
            _factory.FailureInterceptor.ShouldFail = false;
        }
    }

    [Fact]
    public async Task RegistrationEndpoint_IsProtectedByRegistrationRateLimitPolicy()
    {
        var clientIp = "192.168.200.77";
        var rateLimitedClient = _factory.CreateClient();
        rateLimitedClient.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, clientIp);

        // Send 5 permitted requests from this IP
        for (var i = 1; i <= 5; i++)
        {
            var res = await rateLimitedClient.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
            {
                Email = "",
                Password = "",
                BusinessName = ""
            });

            // Reached controller and failed validation (not throttled by rate limiter)
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        // 6th request from same IP must be throttled by RateLimitPolicies.Registration
        var throttledRes = await rateLimitedClient.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = "",
            Password = "",
            BusinessName = ""
        });

        Assert.Equal(HttpStatusCode.TooManyRequests, throttledRes.StatusCode);
        Assert.Equal("application/problem+json", throttledRes.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(throttledRes.Headers.RetryAfter);

        var content = await throttledRes.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(429, problem.Status);
        Assert.Equal("Too Many Requests", problem.Title);
        Assert.Equal("Too many requests. Please try again later.", problem.Detail);
    }
}
