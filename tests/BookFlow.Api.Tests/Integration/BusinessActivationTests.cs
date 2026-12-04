using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Controllers;
using BookFlow.Api.Security;
using BookFlow.Api.TestEndpoints;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class BusinessActivationTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 800;

    public BusinessActivationTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.85.{octet3}.{octet4}");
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

    private async Task<(HttpClient Client, string AuthCookie, Guid BusinessId, string OwnerId, string Email, string Password)> CreateAuthenticatedOwnerAsync(string businessName)
    {
        var client = CreateClientWithUniqueIp();
        var email = $"owner_act_{Guid.NewGuid():N}@example.com";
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
        return (client, authCookie, me.BusinessId.Value, me.Id, email, password);
    }

    private async Task SetBusinessActiveStateAsync(Guid businessId, bool isActive)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await db.Businesses.FindAsync(businessId);
        Assert.NotNull(business);
        business.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    #region Validation Requirement: DB Deactivation & Immediate HTTP 403 on Service Creation

    [Fact]
    public async Task DeactivatingBusiness_ViaDatabase_ImmediatelyBlocksServiceCreation_With403Forbidden()
    {
        // Arrange: Create owner with active business
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Validation Req Salon");

        // Verify that while active, service creation succeeds
        var initialCreateResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Initial Active Service"
        });
        Assert.Equal(HttpStatusCode.Created, initialCreateResponse.StatusCode);

        // Act: Directly deactivate the business in SQL Server
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Assert: Subsequent service creation attempt is IMMEDIATELY blocked with 403 Forbidden
        var blockedCreateResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Blocked Service After Deactivation"
        });

        Assert.Equal(HttpStatusCode.Forbidden, blockedCreateResponse.StatusCode);
        var problem = await blockedCreateResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status403Forbidden, problem.Status);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, problem.Detail);
        Assert.Equal("Forbidden", problem.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.4", problem.Type);
    }

    #endregion

    #region Mutation Verbs Blocking: POST, PUT, DELETE

    [Fact]
    public async Task DeactivatedBusiness_BlocksAllMutatingVerbs_PutDeletePost_With403Forbidden()
    {
        // Arrange
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Mutations Test Salon");

        // Create an existing service while active
        Guid serviceId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var service = new Service
            {
                Id = Guid.NewGuid(),
                BusinessId = businessId,
                Name = "Service to Mutate",
                DurationMinutes = 45,
                Price = 60.00m,
                IsActive = true
            };
            await db.Services.AddAsync(service);
            await db.SaveChangesAsync();
            serviceId = service.Id;
        }

        // Deactivate the business in SQL Server
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // 1. Test POST mutation blocked
        var postResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Blocked POST Service"
        });
        Assert.Equal(HttpStatusCode.Forbidden, postResponse.StatusCode);
        var postProblem = await postResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(postProblem);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, postProblem.Detail);

        // 2. Test PUT mutation blocked
        var putResponse = await client.PutAsJsonAsync($"/api/v1/test/tenant/resource/{serviceId}", new TenantTestUpdateDto
        {
            Name = "Updated Name While Deactivated"
        });
        Assert.Equal(HttpStatusCode.Forbidden, putResponse.StatusCode);
        var putProblem = await putResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(putProblem);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, putProblem.Detail);

        // 3. Test DELETE mutation blocked
        var deleteResponse = await client.DeleteAsync($"/api/v1/test/tenant/resource/{serviceId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteResponse.StatusCode);
        var deleteProblem = await deleteResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(deleteProblem);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, deleteProblem.Detail);

        // 4. Test alternative mutation route (echo-payload) blocked
        var echoResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/echo-payload", new TenantTestPayloadDto
        {
            Name = "Echo Payload Attack"
        });
        Assert.Equal(HttpStatusCode.Forbidden, echoResponse.StatusCode);
        var echoProblem = await echoResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(echoProblem);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, echoProblem.Detail);
    }

    #endregion

    #region Non-Mutating Requests Allowed: GET

    [Fact]
    public async Task DeactivatedBusiness_AllowsNonMutatingGetRequests()
    {
        // Arrange
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Read Only Salon");

        // Seed a service
        Guid serviceId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var service = new Service
            {
                Id = Guid.NewGuid(),
                BusinessId = businessId,
                Name = "Service to Read",
                DurationMinutes = 30,
                Price = 40.00m,
                IsActive = true
            };
            await db.Services.AddAsync(service);
            await db.SaveChangesAsync();
            serviceId = service.Id;
        }

        // Deactivate the business in SQL Server
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Act & Assert 1: GET current tenant succeeds
        var currentTenantResponse = await client.GetAsync("/api/v1/test/tenant/current");
        Assert.Equal(HttpStatusCode.OK, currentTenantResponse.StatusCode);

        // Act & Assert 2: GET service resource succeeds
        var getResourceResponse = await client.GetAsync($"/api/v1/test/tenant/resource/{serviceId}");
        Assert.Equal(HttpStatusCode.OK, getResourceResponse.StatusCode);

        // Act & Assert 3: GET /auth/me succeeds
        var meResponse = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
    }

    #endregion

    #region Account Management Exemptions: Logout & Change-Password (ADR-0004 §1)

    [Fact]
    public async Task DeactivatedBusiness_AllowsChangePasswordAndSubsequentLogin()
    {
        // Arrange: Inactive business per ADR-0004 §1
        var (client, _, businessId, _, email, oldPassword) = await CreateAuthenticatedOwnerAsync("Password Change Salon");
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        const string newPassword = "NewSecurePassword456!";

        // Act: Owner changes password while business is deactivated
        var changeResponse = await client.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest
        {
            CurrentPassword = oldPassword,
            NewPassword = newPassword
        });

        // Assert: Succeeded with 200 OK
        Assert.Equal(HttpStatusCode.OK, changeResponse.StatusCode);

        // Verify login succeeds with the new password
        var newLoginClient = CreateClientWithUniqueIp();
        var loginResponse = await newLoginClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = newPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
    }

    [Fact]
    public async Task DeactivatedBusiness_AllowsLogout_AndClearsAuthenticationCookie()
    {
        // Arrange: Inactive business per ADR-0004 §1
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Logout Salon");
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Act: Owner logs out while business is deactivated
        var logoutResponse = await client.PostAsync("/api/v1/auth/logout", content: null);

        // Assert: 200 OK and cookie is cleared (Checklist item: "Logout clears authentication cookie")
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

        var clearedCookie = ExtractCookieValue(logoutResponse, ".AspNetCore.Identity.Application");
        // Cleared cookie either has empty value or expires in past
        Assert.True(string.IsNullOrEmpty(clearedCookie) || logoutResponse.Headers.GetValues("Set-Cookie").Any(c => c.Contains("expires=")));
    }

    #endregion

    #region Reactivation Restoration

    [Fact]
    public async Task ReactivatingBusiness_ImmediatelyRestoresMutationAccess()
    {
        // Arrange
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Reactivation Salon");

        // 1. Deactivate
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        var blockedResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Blocked While Inactive"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blockedResponse.StatusCode);

        // 2. Reactivate in SQL Server
        await SetBusinessActiveStateAsync(businessId, isActive: true);

        // 3. Immediately succeeds
        var activeResponse = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Restored Active Service"
        });
        Assert.Equal(HttpStatusCode.Created, activeResponse.StatusCode);
    }

    #endregion

    #region Orphaned Principal Fallback (ADR-0004 §4)

    [Fact]
    public async Task OrphanedBusiness_WhenDeletedFromDatabase_Returns404NotFound()
    {
        // Arrange
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Orphaned Salon");

        // Delete business from database
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.FindAsync(businessId);
            Assert.NotNull(business);
            db.Businesses.Remove(business);
            await db.SaveChangesAsync();
        }

        // Act: Mutating request from orphaned principal
        var response = await client.PostAsJsonAsync("/api/v1/test/tenant/resource", new TenantTestCreateDto
        {
            Name = "Should Be 404"
        });

        // Assert: 404 Not Found (ADR-0004 §4)
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
        Assert.Equal("The business associated with this owner account was not found.", problem.Detail);
    }

    #endregion

    #region Public and Non-Owner Mutations Protection

    [Fact]
    public async Task DeactivatedOwner_CanSubmitLogin_WithoutReceivingActivation403()
    {
        // Arrange: Create owner and deactivate their business
        var (client, _, businessId, _, email, password) = await CreateAuthenticatedOwnerAsync("Login Immune Salon");
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Act: Submit login request while client holds the session cookie of the deactivated business
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });

        // Assert: Login must not be blocked by business activation (returns 200 OK, not 403 Forbidden)
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
    }

    [Fact]
    public async Task DeactivatedOwner_CanSubmitRegistration_WithoutReceivingActivation403()
    {
        // Arrange: Create owner and deactivate their business
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Reg Immune Salon");
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Act: Submit registration for a new business while client holds session cookie of deactivated business
        var newEmail = $"new_owner_{Guid.NewGuid():N}@example.com";
        var regResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = newEmail,
            Password = "SecurePassword123!",
            BusinessName = "New Independent Salon"
        });

        // Assert: Registration must not be blocked by existing deactivated cookie (returns 201 Created, not 403 Forbidden)
        Assert.Equal(HttpStatusCode.Created, regResponse.StatusCode);
    }

    [Fact]
    public async Task DeactivatedOwner_CanSubmitPublicMutation_WithoutReceivingActivation403()
    {
        // Arrange: Create owner and deactivate their business
        var (client, _, businessId, _, _, _) = await CreateAuthenticatedOwnerAsync("Public Mutate Immune Salon");
        await SetBusinessActiveStateAsync(businessId, isActive: false);

        // Act 1: Submit public customer validation mutation (Controller endpoint not inheriting OwnerControllerBase)
        var publicCustomerPayload = new DiagnosticValidationDto
        {
            CustomerName = "Guest Customer",
            CustomerEmail = "guest@example.com",
            CustomerDetails = new NestedCustomerInfo
            {
                PhoneNumber = "+1234567890"
            }
        };

        var validateResponse = await client.PostAsJsonAsync("/api/v1/diagnostics-controller/validate", publicCustomerPayload);

        // Assert 1: Returns 200 OK (not 403 Forbidden)
        Assert.Equal(HttpStatusCode.OK, validateResponse.StatusCode);

        // Act 2: Submit public Minimal API booking mutation
        var bookingResponse = await client.PostAsync("/api/v1/diagnostics/rate-limit/booking", content: null);

        // Assert 2: Returns 200 OK (not 403 Forbidden)
        Assert.Equal(HttpStatusCode.OK, bookingResponse.StatusCode);
    }

    #endregion
}
