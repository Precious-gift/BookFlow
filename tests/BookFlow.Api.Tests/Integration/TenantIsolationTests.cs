using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using BookFlow.Api.Controllers;
using BookFlow.Api.Security;
using BookFlow.Api.TestEndpoints;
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
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class TenantIsolationTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 500;

    public TenantIsolationTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.75.{octet3}.{octet4}");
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

    private async Task<(HttpClient Client, string AuthCookie, Guid BusinessId, string OwnerId)> CreateAuthenticatedOwnerAsync(string businessName)
    {
        var client = CreateClientWithUniqueIp();
        var email = $"owner_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";

        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = businessName
        });
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var authCookie = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(authCookie);

        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={authCookie}");
        var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        var me = await meResponse.Content.ReadFromJsonAsync<AuthMeResponse>();
        Assert.NotNull(me);
        Assert.NotNull(me.BusinessId);

        client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Identity.Application={authCookie}");
        return (client, authCookie, me.BusinessId.Value, me.Id);
    }

    #region Architectural Coverage & DTO Audits

    [Fact]
    public void Architecture_AllOwnerFacingControllers_InheritOwnerControllerBase()
    {
        var apiAssembly = typeof(OwnerControllerBase).Assembly;
        var controllerTypes = apiAssembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .ToList();

        // Excluded controllers that do NOT serve owner portal endpoints:
        var excludedTypes = new HashSet<Type>
        {
            typeof(AuthController),
            typeof(CsrfController),
            typeof(DiagnosticsController),
            typeof(PublicBookingController),
            typeof(BookingsController),
            typeof(AdminMetricsController),
            typeof(AdminBusinessesController)
        };

        foreach (var controller in controllerTypes)
        {
            if (excludedTypes.Contains(controller))
            {
                Assert.False(
                    typeof(OwnerControllerBase).IsAssignableFrom(controller),
                    $"Public/system controller {controller.Name} must NOT inherit OwnerControllerBase.");
            }
            else
            {
                // All other controllers (e.g. TenantTestController, future business/services controllers)
                // must inherit OwnerControllerBase
                Assert.True(
                    typeof(OwnerControllerBase).IsAssignableFrom(controller),
                    $"Owner-facing controller {controller.Name} must inherit OwnerControllerBase to enforce tenant isolation.");
            }
        }
    }

    [Fact]
    public void Architecture_OwnerRequestDtos_DoNotExposeBusinessIdProperty()
    {
        var targetAssemblies = new[]
        {
            typeof(OwnerControllerBase).Assembly,
            typeof(RegisterRequest).Assembly
        };

        var types = targetAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass &&
                        (t.Name.EndsWith("Request", StringComparison.OrdinalIgnoreCase) ||
                         t.Name.EndsWith("Dto", StringComparison.OrdinalIgnoreCase) ||
                         t.Name.EndsWith("Payload", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var type in types)
        {
            // Diagnostics DTOs are excluded
            if (type.Name.StartsWith("Diagnostic", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var businessIdProp = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(p => string.Equals(p.Name, "BusinessId", StringComparison.OrdinalIgnoreCase));

            Assert.True(
                businessIdProp == null,
                $"Request DTO/Payload '{type.FullName}' must NOT expose a client-supplied 'BusinessId' property.");
        }
    }

    #endregion

    #region Client-Supplied Tenant Parameter Protection

    [Fact]
    public async Task ClientSuppliedBusinessId_InQueryString_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Query String Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        // Act: Append ?businessId=<guid>
        var response = await client.GetAsync($"/api/v1/test/tenant/current?businessId={maliciousGuid}");

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InTopLevelJsonBody_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Top Level Body Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        var payload = new
        {
            businessId = maliciousGuid,
            name = "Injected Business ID"
        };

        // Act: POST payload with forbidden businessId property
        var response = await client.PostAsJsonAsync("/api/v1/test/tenant/echo-payload", payload);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InNestedJsonBody_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Nested Body Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        var payload = new
        {
            name = "Legitimate Name",
            nested = new
            {
                businessId = maliciousGuid,
                detail = "Nested injection"
            }
        };

        // Act: POST payload with nested forbidden businessId
        var response = await client.PostAsJsonAsync("/api/v1/test/tenant/echo-payload", payload);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InFormUrlEncoded_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Form Url Encoded Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        var formContent = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("name", "Injected Form"),
            new KeyValuePair<string, string>("businessId", maliciousGuid.ToString())
        });

        // Act: POST form-urlencoded with forbidden businessId parameter
        var response = await client.PostAsync("/api/v1/test/tenant/form-endpoint", formContent);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InMultipartFormData_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Multipart Form Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        using var multipartContent = new MultipartFormDataContent();
        multipartContent.Add(new StringContent("Injected Multipart"), "name");
        multipartContent.Add(new StringContent(maliciousGuid.ToString()), "businessId");

        // Act: POST multipart form with forbidden businessId field
        var response = await client.PostAsync("/api/v1/test/tenant/form-endpoint", multipartContent);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InDeleteRequestBody_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("DELETE Body Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/test/tenant/delete-with-body")
        {
            Content = JsonContent.Create(new
            {
                name = "Delete With Injected BusinessId",
                businessId = maliciousGuid
            })
        };

        // Act: DELETE request containing forbidden businessId body property
        var response = await client.SendAsync(request);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_InCollectionJsonBody_Returns400BadRequest()
    {
        // Arrange
        var (client, _, _, _) = await CreateAuthenticatedOwnerAsync("Collection Attack Salon");
        var maliciousGuid = Guid.NewGuid();

        var items = new[]
        {
            new { name = "Item 1", businessId = (Guid?)null },
            new { name = "Item 2", businessId = (Guid?)maliciousGuid }
        };

        // Act: POST collection containing forbidden businessId property
        var response = await client.PostAsJsonAsync("/api/v1/test/tenant/collection-payload", items);

        // Assert: 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task LegitimateFormAndBodyRequests_SucceedWithResolvedTenant()
    {
        // Arrange
        var (client, _, businessId, _) = await CreateAuthenticatedOwnerAsync("Legitimate Form Salon");

        // 1. Legitimate FormUrlEncoded request without forbidden businessId
        var formContent = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("name", "Valid Form Submission")
        });
        var formResponse = await client.PostAsync("/api/v1/test/tenant/form-endpoint", formContent);
        Assert.Equal(HttpStatusCode.OK, formResponse.StatusCode);
        var formBody = await formResponse.Content.ReadAsStringAsync();
        Assert.Contains("Valid Form Submission", formBody);
        Assert.Contains(businessId.ToString(), formBody);

        // 2. Legitimate DELETE request with valid body
        var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/test/tenant/delete-with-body")
        {
            Content = JsonContent.Create(new
            {
                name = "Legitimate Delete Payload"
            })
        };
        var deleteResponse = await client.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
        var deleteBody = await deleteResponse.Content.ReadAsStringAsync();
        Assert.Contains("Legitimate Delete Payload", deleteBody);
        Assert.Contains(businessId.ToString(), deleteBody);

        // 3. Legitimate collection payload
        var items = new[]
        {
            new { name = "Safe Item 1" },
            new { name = "Safe Item 2" }
        };
        var colResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/collection-payload", items);
        Assert.Equal(HttpStatusCode.OK, colResponse.StatusCode);
        var colBody = await colResponse.Content.ReadAsStringAsync();
        Assert.Contains("\"count\":2", colBody);
        Assert.Contains(businessId.ToString(), colBody);
    }

    #endregion

    #region Tenant Isolation Scenarios (Read, Mutate, Delete, Cross-Tenant)

    [Fact]
    public async Task OwnerA_AccessingOwnResource_Returns200OK()
    {
        // Arrange
        var (clientA, _, businessIdA, _) = await CreateAuthenticatedOwnerAsync("Owner A Salon");

        // Seed a service belonging to Business A
        var serviceA = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdA,
            Name = "Haircut",
            DurationMinutes = 30,
            Price = 25.00m,
            IsActive = true
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Services.AddAsync(serviceA);
            await db.SaveChangesAsync();
        }

        // Act: Owner A accesses their own service
        var response = await clientA.GetAsync($"/api/v1/test/tenant/resource/{serviceA.Id}");

        // Assert: 200 OK
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Haircut", content);
    }

    [Fact]
    public async Task OwnerA_AccessingOwnerBResource_Returns404NotFound()
    {
        // Arrange: Create Owner A and Owner B
        var (clientA, _, _, _) = await CreateAuthenticatedOwnerAsync("Isolation Owner A");
        var (_, _, businessIdB, _) = await CreateAuthenticatedOwnerAsync("Isolation Owner B");

        // Seed service belonging to Business B
        var serviceB = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            Name = "Secret VIP Service B",
            DurationMinutes = 60,
            Price = 150.00m,
            IsActive = true
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Services.AddAsync(serviceB);
            await db.SaveChangesAsync();
        }

        // Act: Owner A attempts to read Owner B's service
        var response = await clientA.GetAsync($"/api/v1/test/tenant/resource/{serviceB.Id}");

        // Assert: 404 Not Found (zero leakage of resource existence)
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OwnerA_ModifyingOwnerBResource_Returns404NotFound_AndDatabaseUnchanged()
    {
        // Arrange
        var (clientA, _, _, _) = await CreateAuthenticatedOwnerAsync("Mutation Attacker A");
        var (_, _, businessIdB, _) = await CreateAuthenticatedOwnerAsync("Victim Business B");

        const string originalName = "Original Service B";
        var serviceB = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            Name = originalName,
            DurationMinutes = 45,
            Price = 60.00m,
            IsActive = true
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Services.AddAsync(serviceB);
            await db.SaveChangesAsync();
        }

        // Act: Owner A attempts to update Owner B's service
        var updatePayload = new TenantTestUpdateDto { Name = "Hacked Service Name" };
        var response = await clientA.PutAsJsonAsync($"/api/v1/test/tenant/resource/{serviceB.Id}", updatePayload);

        // Assert: 404 Not Found
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        // Assert: Database record was NOT modified
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var fetched = await db.Services.FindAsync(serviceB.Id);
            Assert.NotNull(fetched);
            Assert.Equal(originalName, fetched.Name);
        }
    }

    [Fact]
    public async Task OwnerA_DeletingOwnerBResource_Returns404NotFound_AndDatabaseUnchanged()
    {
        // Arrange
        var (clientA, _, _, _) = await CreateAuthenticatedOwnerAsync("Deletion Attacker A");
        var (_, _, businessIdB, _) = await CreateAuthenticatedOwnerAsync("Victim Business B Deletion");

        var serviceB = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            Name = "Preserved Service B",
            DurationMinutes = 45,
            Price = 60.00m,
            IsActive = true
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Services.AddAsync(serviceB);
            await db.SaveChangesAsync();
        }

        // Act: Owner A attempts to delete Owner B's service
        var response = await clientA.DeleteAsync($"/api/v1/test/tenant/resource/{serviceB.Id}");

        // Assert: 404 Not Found
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        // Assert: Database record still exists
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var fetched = await db.Services.FindAsync(serviceB.Id);
            Assert.NotNull(fetched);
        }
    }

    [Fact]
    public async Task OrphanedOwnerSession_Returns404NotFound()
    {
        // Arrange: Register & Login Owner, then delete their Business record from SQL Server
        var (client, _, businessId, _) = await CreateAuthenticatedOwnerAsync("To-Be-Deleted Business");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.FindAsync(businessId);
            Assert.NotNull(business);
            db.Businesses.Remove(business);
            await db.SaveChangesAsync();
        }

        // Act: Invoke tenant-scoped endpoint with active cookie
        var response = await client.GetAsync("/api/v1/test/tenant/current");

        // Assert: 404 Not Found per ADR-0004 §4
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NestedResourceAccess_AcrossTenants_Returns404NotFound()
    {
        // Arrange: Owner A and Owner B
        var (clientA, _, businessIdA, _) = await CreateAuthenticatedOwnerAsync("Nested Tenant A");
        var (_, _, businessIdB, _) = await CreateAuthenticatedOwnerAsync("Nested Tenant B");

        var customerA = new Customer
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdA,
            Name = "Customer A",
            NormalizedPhone = "+15550001",
            IsPhoneValid = true
        };

        var customerB = new Customer
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            Name = "Customer B",
            NormalizedPhone = "+15550002",
            IsPhoneValid = true
        };

        var serviceB = new Service
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            Name = "Service B",
            DurationMinutes = 30,
            Price = 50m
        };

        var appointmentB = new Appointment
        {
            Id = Guid.NewGuid(),
            BusinessId = businessIdB,
            CustomerId = customerB.Id,
            ServiceId = serviceB.Id,
            ReferenceCode = "REF-B1",
            StartTime = DateTime.UtcNow.AddDays(1),
            EndTime = DateTime.UtcNow.AddDays(1).AddMinutes(30),
            ServiceNameSnapshot = "Service B",
            ServicePriceSnapshot = 50m,
            ServiceDurationSnapshot = 30
        };

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Customers.AddRangeAsync(customerA, customerB);
            await db.Services.AddAsync(serviceB);
            await db.Appointments.AddAsync(appointmentB);
            await db.SaveChangesAsync();
        }

        // Act: Owner A requests their own customer ID but Owner B's appointment ID
        var response = await clientA.GetAsync(
            $"/api/v1/test/tenant/nested-resource/{customerA.Id}/appointment/{appointmentB.Id}");

        // Assert: 404 Not Found
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AdministratorAccess_ToOwnerEndpoints_Returns403Forbidden()
    {
        // Arrange: Seed and authenticate Administrator
        var client = CreateClientWithUniqueIp();
        var adminEmail = $"admin_isolation_{Guid.NewGuid():N}@example.com";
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
            await userManager.CreateAsync(adminUser, adminPassword);
            await userManager.AddToRoleAsync(adminUser, "Admin");
        }

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = adminEmail,
            Password = adminPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var authCookie = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(authCookie);
        client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Identity.Application={authCookie}");

        // Verify Admin accessing GET /api/v1/auth/me returns 200 with role Admin and null businessId
        var meResponse = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.Content.ReadFromJsonAsync<AuthMeResponse>();
        Assert.NotNull(me);
        Assert.Equal("Admin", me.Role);
        Assert.Null(me.BusinessId);

        // Act: Administrator attempts to access an owner tenant endpoint
        var tenantResponse = await client.GetAsync("/api/v1/test/tenant/current");

        // Assert: 403 Forbidden (Admin is not an Owner, cannot access owner endpoints)
        Assert.Equal(HttpStatusCode.Forbidden, tenantResponse.StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedRequest_ToOwnerEndpoint_Returns401Unauthorized()
    {
        // Arrange
        var client = CreateClientWithUniqueIp();

        // Act: Access tenant endpoint without authentication cookie
        var response = await client.GetAsync("/api/v1/test/tenant/current");

        // Assert: 401 Unauthorized
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProductionEnvironment_ExcludesTenantTestController()
    {
        using var prodFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
            });

        var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        // Tenant test controller MUST NOT be mapped in Production -> returns 404
        var response = await client.GetAsync("/api/v1/test/tenant/current");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    #endregion
}

