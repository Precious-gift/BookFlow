using System.Net;
using System.Net.Http.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Application.Models.ServiceCatalog;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class ServiceCatalogEndpointTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 1800;

    public ServiceCatalogEndpointTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanCreateListUpdateAndReactivateService()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Service Lifecycle Business");

        var createResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.NotNull(created);

        var listResponse = await owner.Client.GetAsync("/api/v1/services");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listed = await listResponse.Content.ReadFromJsonAsync<List<ServiceResponse>>();
        Assert.NotNull(listed);
        Assert.Contains(listed, service => service.Id == created.Id && service.IsActive);

        var updateResponse = await owner.Client.PutAsJsonAsync(
            $"/api/v1/services/{created.Id}",
            new { name = "Updated Haircut", durationMinutes = 45, price = 30.50m, isActive = false });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.NotNull(updated);
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal("Updated Haircut", updated.Name);
        Assert.False(updated.IsActive);

        var reactivationResponse = await owner.Client.PutAsJsonAsync(
            $"/api/v1/services/{created.Id}",
            new { name = updated.Name, durationMinutes = updated.DurationMinutes, price = updated.Price, isActive = true });
        Assert.Equal(HttpStatusCode.OK, reactivationResponse.StatusCode);
        var reactivated = await reactivationResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.NotNull(reactivated);
        Assert.Equal(created.Id, reactivated.Id);
        Assert.True(reactivated.IsActive);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var persisted = await db.Services.SingleAsync(service => service.Id == created.Id);
        Assert.Equal(owner.BusinessId, persisted.BusinessId);
        Assert.Equal(30.50m, persisted.Price);
        Assert.Equal(45, persisted.DurationMinutes);
        Assert.True(persisted.IsActive);
    }

    [Fact]
    public async Task SoftDeactivation_PreservesServiceIdentityAndAppointmentHistory()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Soft Deactivation Business");
        var createResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        var created = await createResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created);

        var customerId = Guid.NewGuid();
        var appointmentId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            await db.Customers.AddAsync(new Customer
            {
                Id = customerId,
                BusinessId = owner.BusinessId,
                Name = "History Customer",
                NormalizedPhone = $"+1555{Guid.NewGuid():N}"[..15],
                IsPhoneValid = true
            });
            await db.Appointments.AddAsync(new Appointment
            {
                Id = appointmentId,
                BusinessId = owner.BusinessId,
                CustomerId = customerId,
                ServiceId = created.Id,
                ReferenceCode = $"HIST-{Guid.NewGuid():N}"[..12],
                StartTime = DateTime.UtcNow.AddDays(1),
                EndTime = DateTime.UtcNow.AddDays(1).AddMinutes(30),
                Status = AppointmentStatus.Pending,
                ServiceNameSnapshot = created.Name,
                ServicePriceSnapshot = created.Price,
                ServiceDurationSnapshot = created.DurationMinutes
            });
            await db.SaveChangesAsync();
        }

        var deactivateResponse = await owner.Client.PutAsJsonAsync(
            $"/api/v1/services/{created.Id}",
            new { name = created.Name, durationMinutes = created.DurationMinutes, price = created.Price, isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);
        var deactivated = await deactivateResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.NotNull(deactivated);
        Assert.Equal(created.Id, deactivated.Id);
        Assert.False(deactivated.IsActive);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var persistedService = await db.Services.SingleAsync(service => service.Id == created.Id);
            var persistedAppointment = await db.Appointments.SingleAsync(appointment => appointment.Id == appointmentId);
            Assert.Equal(owner.BusinessId, persistedService.BusinessId);
            Assert.False(persistedService.IsActive);
            Assert.Equal(created.Id, persistedAppointment.ServiceId);
            Assert.Equal(owner.BusinessId, persistedAppointment.BusinessId);
        }

        var catalogResponse = await owner.Client.GetAsync("/api/v1/services");
        var catalog = await catalogResponse.Content.ReadFromJsonAsync<List<ServiceResponse>>();
        Assert.Equal(HttpStatusCode.OK, catalogResponse.StatusCode);
        Assert.NotNull(catalog);
        Assert.Contains(catalog, service => service.Id == created.Id && !service.IsActive);
    }

    [Fact]
    public async Task TenantScopedListAndUpdate_PreventCrossBusinessAccess()
    {
        var ownerA = await CreateAuthenticatedOwnerAsync("Catalog Owner A");
        var ownerB = await CreateAuthenticatedOwnerAsync("Catalog Owner B");
        var createResponse = await ownerB.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        var serviceB = await createResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(serviceB);

        var listA = await ownerA.Client.GetFromJsonAsync<List<ServiceResponse>>("/api/v1/services");
        Assert.NotNull(listA);
        Assert.Empty(listA);
        Assert.DoesNotContain(listA, service => service.Id == serviceB.Id);

        var crossTenantUpdate = await ownerA.Client.PutAsJsonAsync(
            $"/api/v1/services/{serviceB.Id}",
            new { name = "Cross Tenant Attempt", durationMinutes = 60, price = 99m, isActive = false });
        Assert.Equal(HttpStatusCode.NotFound, crossTenantUpdate.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var unchanged = await db.Services.SingleAsync(service => service.Id == serviceB.Id);
        Assert.Equal("Haircut", unchanged.Name);
        Assert.True(unchanged.IsActive);
        Assert.Equal(ownerB.BusinessId, unchanged.BusinessId);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(1441)]
    public async Task InvalidDuration_Returns400_AndDoesNotPersist(int durationMinutes)
    {
        var owner = await CreateAuthenticatedOwnerAsync("Validation Duration Business");
        var response = await owner.Client.PostAsJsonAsync(
            "/api/v1/services",
            new { name = "Invalid Duration", durationMinutes, price = 10m, isActive = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains("durationMinutes", problem.Errors.Keys);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        Assert.DoesNotContain(await db.Services.Where(service => service.BusinessId == owner.BusinessId).ToListAsync(),
            service => service.Name == "Invalid Duration");
    }

    [Fact]
    public async Task MissingRequiredPropertiesAndNegativePrice_Return400()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Validation Completeness Business");

        var missingResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", new { name = "Incomplete" });
        Assert.Equal(HttpStatusCode.BadRequest, missingResponse.StatusCode);
        var missingProblem = await missingResponse.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(missingProblem);
        Assert.Contains("durationMinutes", missingProblem.Errors.Keys);
        Assert.Contains("price", missingProblem.Errors.Keys);
        Assert.Contains("isActive", missingProblem.Errors.Keys);

        var negativeResponse = await owner.Client.PostAsJsonAsync(
            "/api/v1/services",
            new { name = "Negative Price", durationMinutes = 30, price = -1m, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, negativeResponse.StatusCode);
        var negativeProblem = await negativeResponse.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(negativeProblem);
        Assert.Contains("price", negativeProblem.Errors.Keys);
    }

    [Fact]
    public async Task InvalidUpdate_Returns400AndLeavesPersistedServiceUnchanged()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Invalid Update Business");
        var createResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        var created = await createResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created);

        var response = await owner.Client.PutAsJsonAsync(
            $"/api/v1/services/{created.Id}",
            new { name = "Should Not Persist", durationMinutes = 4, price = -2m, isActive = false });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var unchanged = await db.Services.SingleAsync(service => service.Id == created.Id);
        Assert.Equal("Haircut", unchanged.Name);
        Assert.Equal(30, unchanged.DurationMinutes);
        Assert.Equal(25m, unchanged.Price);
        Assert.True(unchanged.IsActive);
    }

    [Fact]
    public async Task DeactivatedBusiness_AllowsCatalogReadButBlocksCreateAndUpdate()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Inactive Business Catalog");
        var createResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        var created = await createResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(created);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.SingleAsync(candidate => candidate.Id == owner.BusinessId);
            business.IsActive = false;
            await db.SaveChangesAsync();
        }

        var readResponse = await owner.Client.GetAsync("/api/v1/services");
        Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);

        var postResponse = await owner.Client.PostAsJsonAsync("/api/v1/services", ValidPayload());
        Assert.Equal(HttpStatusCode.Forbidden, postResponse.StatusCode);

        var putResponse = await owner.Client.PutAsJsonAsync(
            $"/api/v1/services/{created.Id}",
            new { name = "Blocked Update", durationMinutes = 60, price = 50m, isActive = false });
        Assert.Equal(HttpStatusCode.Forbidden, putResponse.StatusCode);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var unchanged = await verifyDb.Services.SingleAsync(service => service.Id == created.Id);
        Assert.Equal("Haircut", unchanged.Name);
        Assert.True(unchanged.IsActive);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_IsRejectedByTenantInfrastructure()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Tenant Identifier Service Business");

        var response = await owner.Client.PostAsJsonAsync("/api/v1/services", new
        {
            name = "Injected Tenant Service",
            durationMinutes = 30,
            price = 20m,
            isActive = true,
            businessId = Guid.NewGuid()
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
    }

    [Fact]
    public async Task UnauthenticatedGetAndDeleteAreNotAvailable()
    {
        using var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());

        var getResponse = await client.GetAsync("/api/v1/services");
        Assert.Equal(HttpStatusCode.Unauthorized, getResponse.StatusCode);

        var deleteResponse = await client.DeleteAsync($"/api/v1/services/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteResponse.StatusCode);
    }

    private async Task<(HttpClient Client, Guid BusinessId)> CreateAuthenticatedOwnerAsync(string businessName)
    {
        var client = CreateClientWithUniqueIp();
        var email = $"service_owner_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";

        var registration = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = businessName
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = ExtractCookieValue(login, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookie);
        client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Identity.Application={cookie}");

        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        Assert.NotNull(me);
        Assert.True(me.BusinessId.HasValue);
        return (client, me.BusinessId.Value);
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.91.{octet3}.{octet4}");
        return client;
    }

    private static object ValidPayload() => new
    {
        name = "Haircut",
        durationMinutes = 30,
        price = 25m,
        isActive = true
    };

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
}
