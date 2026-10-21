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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class BookFlowAuthTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_Test_Auth_{Guid.NewGuid():N}";
    public string ConnectionString => $"Server=(localdb)\\mssqllocaldb;Database={_dbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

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

            // For automated integration testing, set validation interval to Zero so security stamp updates are evaluated on every request
            services.Configure<SecurityStampValidatorOptions>(options =>
            {
                options.ValidationInterval = TimeSpan.Zero;
            });

            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<BookFlowDbContext>));
            if (descriptor != null)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<BookFlowDbContext>((_, options) =>
            {
                options.UseSqlServer(ConnectionString);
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

public class AuthEndpointTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 1;

    public AuthEndpointTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.70.{octet3}.{octet4}");
        return client;
    }

    private static string? ExtractCookieValue(HttpResponseMessage response, string cookieName)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return null;
        }

        foreach (var cookieHeader in setCookies)
        {
            var parts = cookieHeader.Split(';');
            var nameValue = parts[0].Split('=', 2);
            if (nameValue[0].Trim().Equals(cookieName, StringComparison.OrdinalIgnoreCase))
            {
                return nameValue.Length > 1 ? nameValue[1].Trim() : string.Empty;
            }
        }

        return null;
    }

    [Fact]
    public async Task ValidLogin_SetsHttpOnlySameSiteLaxCookie_AndGetCurrentUserReturnsOwnerWithBusinessId()
    {
        // Arrange: Register a new owner
        var client = CreateClientWithUniqueIp();
        var email = $"login_owner_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        const string businessName = "Login Test Salon";

        var registerResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = businessName
        });
        Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);

        // Act: Login with valid credentials
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });

        // Assert: 200 OK
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        // Assert: Set-Cookie with HttpOnly and SameSite=Lax
        Assert.True(loginResponse.Headers.Contains("Set-Cookie"), "Login response must contain Set-Cookie header.");
        var setCookies = loginResponse.Headers.GetValues("Set-Cookie").ToList();
        var authCookieHeader = setCookies.FirstOrDefault(c => c.Contains(".AspNetCore.Identity.Application"));
        Assert.NotNull(authCookieHeader);
        Assert.Contains("httponly", authCookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", authCookieHeader, StringComparison.OrdinalIgnoreCase);

        // Act: Invoke GET /api/v1/auth/me using the issued cookie
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");

        var meResponse = await client.SendAsync(meRequest);

        // Assert: GET /api/v1/auth/me returns role "Owner" with non-null businessId
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var meContent = await meResponse.Content.ReadAsStringAsync();
        var me = JsonSerializer.Deserialize<AuthMeResponse>(meContent, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(me);
        Assert.Equal(email, me.Email);
        Assert.Equal("Owner", me.Role);
        Assert.NotNull(me.BusinessId);
        Assert.NotEqual(Guid.Empty, me.BusinessId.Value);

        // Verify business in DB matches
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await dbContext.Businesses.FirstOrDefaultAsync(b => b.Id == me.BusinessId.Value);
        Assert.NotNull(business);
        Assert.Equal(businessName, business.Name);
    }

    [Fact]
    public async Task AdminLogin_GetCurrentUserReturnsRoleAdminWithNullBusinessId()
    {
        // Arrange: Seed an Administrator user directly into Identity store
        var client = CreateClientWithUniqueIp();
        var adminEmail = $"admin_{Guid.NewGuid():N}@example.com";
        const string adminPassword = "AdminPassword123!";

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new IdentityRole("Admin"));
            }

            var adminUser = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail
            };

            var createResult = await userManager.CreateAsync(adminUser, adminPassword);
            Assert.True(createResult.Succeeded, "Admin user creation must succeed.");

            var roleResult = await userManager.AddToRoleAsync(adminUser, "Admin");
            Assert.True(roleResult.Succeeded, "Assigning Admin role must succeed.");
        }

        // Act: Login as Admin
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = adminEmail,
            Password = adminPassword
        });

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act: Call GET /api/v1/auth/me
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");

        var meResponse = await client.SendAsync(meRequest);

        // Assert: Admin role with null businessId
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var meContent = await meResponse.Content.ReadAsStringAsync();
        var me = JsonSerializer.Deserialize<AuthMeResponse>(meContent, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(me);
        Assert.Equal(adminEmail, me.Email);
        Assert.Equal("Admin", me.Role);
        Assert.Null(me.BusinessId);
    }

    [Fact]
    public async Task DeterministicRoleResolution_UserWithBothAdminAndOwnerRoles_ResolvesToAdminWithNullBusinessId()
    {
        // Arrange: Seed a user who has BOTH "Admin" and "Owner" roles
        var client = CreateClientWithUniqueIp();
        var multiRoleEmail = $"multirole_{Guid.NewGuid():N}@example.com";
        const string password = "MultiRolePassword123!";

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();

            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new IdentityRole("Admin"));
            }
            if (!await roleManager.RoleExistsAsync("Owner"))
            {
                await roleManager.CreateAsync(new IdentityRole("Owner"));
            }

            var user = new ApplicationUser
            {
                UserName = multiRoleEmail,
                Email = multiRoleEmail
            };

            var createResult = await userManager.CreateAsync(user, password);
            Assert.True(createResult.Succeeded);

            // Add to BOTH roles
            await userManager.AddToRoleAsync(user, "Owner");
            await userManager.AddToRoleAsync(user, "Admin");

            // Create a business record for this user
            var business = new Business
            {
                Id = Guid.NewGuid(),
                OwnerId = user.Id,
                Name = "MultiRole Business",
                Slug = $"multirole-{Guid.NewGuid():N}",
                IsActive = true,
                TimeZoneId = "UTC",
                CurrencyCode = "USD",
                CurrencySymbol = "$"
            };
            await dbContext.Businesses.AddAsync(business);
            await dbContext.SaveChangesAsync();
        }

        // Act: Login
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = multiRoleEmail,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act: Invoke GET /api/v1/auth/me
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");
        var meResponse = await client.SendAsync(meRequest);

        // Assert: Deterministically resolves to Admin with null businessId
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var meContent = await meResponse.Content.ReadAsStringAsync();
        var me = JsonSerializer.Deserialize<AuthMeResponse>(meContent, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(me);
        Assert.Equal(multiRoleEmail, me.Email);
        Assert.Equal("Admin", me.Role);
        Assert.Null(me.BusinessId);
    }

    [Fact]
    public async Task UserWithNoRole_Returns401Unauthorized()
    {
        // Arrange: Seed a user with no assigned role
        var client = CreateClientWithUniqueIp();
        var noRoleEmail = $"norole_{Guid.NewGuid():N}@example.com";
        const string password = "NoRolePassword123!";

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                UserName = noRoleEmail,
                Email = noRoleEmail
            };
            var createResult = await userManager.CreateAsync(user, password);
            Assert.True(createResult.Succeeded);
        }

        // Act: Login
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = noRoleEmail,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act: Invoke GET /api/v1/auth/me
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");
        var meResponse = await client.SendAsync(meRequest);

        // Assert: 401 Unauthorized because user lacks authorized role
        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);
    }

    [Fact]
    public async Task OrphanedOwner_Returns404NotFound()
    {
        // Arrange: Register owner, then remove their Business entity to simulate orphaned principal
        var client = CreateClientWithUniqueIp();
        var email = $"orphaned_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = "To Be Deleted Business"
        });
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        // Remove the Business record from DB
        using (var scope = _factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);

            var business = await dbContext.Businesses.FirstOrDefaultAsync(b => b.OwnerId == user.Id);
            Assert.NotNull(business);
            dbContext.Businesses.Remove(business);
            await dbContext.SaveChangesAsync();
        }

        // Act: Login
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act: Call GET /api/v1/auth/me
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");
        var meResponse = await client.SendAsync(meRequest);

        // Assert: 404 Not Found per ADR-0004 §4
        Assert.Equal(HttpStatusCode.NotFound, meResponse.StatusCode);
        var content = await meResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
        Assert.NotNull(problem);
        Assert.Equal(404, problem.Status);
        Assert.Equal("Not Found", problem.Title);
    }

    [Fact]
    public async Task Logout_ClearsAuthenticationCookie_AndBlocksSubsequentProtectedAccess()
    {
        // Arrange: Register and login
        var client = CreateClientWithUniqueIp();
        var email = $"logout_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = "Logout Test Business"
        });
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act: Call POST /api/v1/auth/logout with auth cookie
        var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        logoutRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");

        var logoutResponse = await client.SendAsync(logoutRequest);

        // Assert: 200 OK
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

        // Assert: Set-Cookie header contains expired/cleared cookie
        Assert.True(logoutResponse.Headers.Contains("Set-Cookie"), "Logout must return Set-Cookie to clear cookie.");
        var setCookies = logoutResponse.Headers.GetValues("Set-Cookie").ToList();
        var clearedCookie = setCookies.FirstOrDefault(c => c.Contains(".AspNetCore.Identity.Application"));
        Assert.NotNull(clearedCookie);
        Assert.True(
            clearedCookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase) ||
            clearedCookie.Contains("max-age=0", StringComparison.OrdinalIgnoreCase) ||
            clearedCookie.StartsWith(".AspNetCore.Identity.Application=;"),
            $"Expected cleared cookie header, but got: {clearedCookie}");

        // Act: Attempt to access protected GET /api/v1/auth/me without cookie
        var unauthenticatedMe = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedMe.StatusCode);
    }

    [Fact]
    public async Task Login_WithNonExistentEmail_Returns401ProblemDetails_WithoutEnumerationDetails()
    {
        // Arrange
        var client = CreateClientWithUniqueIp();
        var request = new LoginRequest
        {
            Email = $"nonexistent_{Guid.NewGuid():N}@example.com",
            Password = "SomePassword123!"
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", request);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
        Assert.Equal("Unauthorized", problem.Title);
        Assert.Equal("Invalid email or password.", problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.2", problem.Type);
        Assert.True(problem.Extensions.ContainsKey("traceId"));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Login_WithIncorrectPassword_ReturnsIdentical401ProblemDetails()
    {
        // Arrange: Register owner first
        var client = CreateClientWithUniqueIp();
        var email = $"wrong_pwd_{Guid.NewGuid():N}@example.com";
        const string correctPassword = "CorrectPassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = correctPassword,
            BusinessName = "Wrong Pwd Salon"
        });
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        // Act: Login with wrong password
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = "WrongPassword999!"
        });

        // Assert: 401 Unauthorized with identical error detail
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var content = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(401, problem.Status);
        Assert.Equal("Unauthorized", problem.Title);
        Assert.Equal("Invalid email or password.", problem.Detail);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("", "ValidPassword123!", "email")]
    [InlineData("   ", "ValidPassword123!", "email")]
    [InlineData("not-an-email", "ValidPassword123!", "email")]
    [InlineData("valid@example.com", "", "password")]
    [InlineData("valid@example.com", "   ", "password")]
    public async Task Login_MissingOrMalformedFields_Returns400ProblemDetails_WithCamelCaseKeys(
        string email, string password, string expectedErrorField)
    {
        // Arrange
        var client = CreateClientWithUniqueIp();
        var request = new LoginRequest
        {
            Email = email,
            Password = password
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", request);

        // Assert: 400 Bad Request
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
        Assert.Contains(expectedErrorField, (IDictionary<string, string[]>)problem.Errors);
    }

    [Fact]
    public async Task LoginRateLimiting_Allows5RequestsPerMinute_And6thReturns429TooManyRequests()
    {
        // Arrange: Use isolated client IP
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var testIp = $"192.168.99.{Interlocked.Increment(ref _ipCounter) % 250 + 1}";
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, testIp);

        var request = new LoginRequest
        {
            Email = "rate_limit_test@example.com",
            Password = "WrongPassword123!"
        };

        // Act: First 5 requests should pass rate limiter (returning 401 Unauthorized due to bad creds)
        for (var i = 1; i <= 5; i++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/login", request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // Act: 6th request within 1-minute window must be rate-limited
        var rateLimitedResponse = await client.PostAsJsonAsync("/api/v1/auth/login", request);

        // Assert: 429 Too Many Requests
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimitedResponse.StatusCode);
        Assert.NotNull(rateLimitedResponse.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", rateLimitedResponse.Content.Headers.ContentType.MediaType);

        var content = await rateLimitedResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(429, problem.Status);
        Assert.Equal("Too Many Requests", problem.Title);

        // Assert: Different IP is NOT blocked
        var otherClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        otherClient.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "10.99.88.77");
        var otherResponse = await otherClient.PostAsJsonAsync("/api/v1/auth/login", request);
        Assert.Equal(HttpStatusCode.Unauthorized, otherResponse.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_ValidCredentials_UpdatesPasswordAndSecurityStamp_AndInvalidatesPriorSession()
    {
        // Arrange: Register owner and login
        var client = CreateClientWithUniqueIp();
        var email = $"pwd_change_{Guid.NewGuid():N}@example.com";
        const string oldPassword = "OldPassword123!";
        const string newPassword = "NewPassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = oldPassword,
            BusinessName = "Password Change Salon"
        });
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = oldPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var originalCookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(originalCookieValue);

        // Verify initial session cookie works
        var initialMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        initialMeRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={originalCookieValue}");
        var initialMeResponse = await client.SendAsync(initialMeRequest);
        Assert.Equal(HttpStatusCode.OK, initialMeResponse.StatusCode);

        // Capture original security stamp
        string? originalSecurityStamp;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            originalSecurityStamp = user.SecurityStamp;
        }

        // Act: Change password using the active session
        var changeRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/change-password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = oldPassword,
                NewPassword = newPassword,
                ConfirmPassword = newPassword
            })
        };
        changeRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={originalCookieValue}");

        var changeResponse = await client.SendAsync(changeRequest);

        // Assert: 200 OK
        Assert.Equal(HttpStatusCode.OK, changeResponse.StatusCode);

        // Assert: Security stamp changed in DB
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.NotEqual(originalSecurityStamp, user.SecurityStamp);
        }

        // Assert: The OLD session cookie is now rejected because security-stamp validation occurs
        var oldSessionMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        oldSessionMeRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={originalCookieValue}");
        var oldSessionMeResponse = await client.SendAsync(oldSessionMeRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, oldSessionMeResponse.StatusCode);

        // Assert: Old password no longer authenticates
        var oldLoginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = oldPassword
        });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLoginResponse.StatusCode);

        // Assert: New password authenticates successfully and returns a fresh session cookie
        var newLoginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = newPassword
        });
        Assert.Equal(HttpStatusCode.OK, newLoginResponse.StatusCode);

        var newCookieValue = ExtractCookieValue(newLoginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(newCookieValue);

        // Assert: New session cookie successfully accesses protected endpoint
        var newSessionMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        newSessionMeRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={newCookieValue}");
        var newSessionMeResponse = await client.SendAsync(newSessionMeRequest);
        Assert.Equal(HttpStatusCode.OK, newSessionMeResponse.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_IncorrectCurrentPassword_Returns400ProblemDetails()
    {
        // Arrange: Register owner and login
        var client = CreateClientWithUniqueIp();
        var email = $"pwd_wrong_curr_{Guid.NewGuid():N}@example.com";
        const string oldPassword = "OldPassword123!";

        await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = oldPassword,
            BusinessName = "Wrong Current Salon"
        });

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = oldPassword
        });
        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");

        // Act: Submit wrong current password
        var changeRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/change-password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = "IncorrectCurrentPassword!",
                NewPassword = "ValidNewPassword123!"
            })
        };
        changeRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");

        var changeResponse = await client.SendAsync(changeRequest);

        // Assert: 400 Bad Request with currentPassword error
        Assert.Equal(HttpStatusCode.BadRequest, changeResponse.StatusCode);
        var content = await changeResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Contains("currentPassword", (IDictionary<string, string[]>)problem.Errors);
    }

    [Fact]
    public async Task ChangePassword_Unauthenticated_Returns401ProblemDetails()
    {
        // Arrange
        var client = CreateClientWithUniqueIp();

        // Act: Call change-password without cookie
        var response = await client.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = "AnyPassword123!",
            NewPassword = "NewPassword123!"
        });

        // Assert: 401 Unauthorized
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
    }

    [Fact]
    public async Task GetCurrentUser_Unauthenticated_Returns401ProblemDetails()
    {
        // Arrange
        var client = CreateClientWithUniqueIp();

        // Act
        var response = await client.GetAsync("/api/v1/auth/me");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
    }
}
