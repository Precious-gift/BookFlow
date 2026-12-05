using System.Net;
using System.Net.Http.Json;
using BookFlow.Api.Security;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Application.Models.BusinessProfile;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class BusinessProfileEndpointTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 1200;

    public BusinessProfileEndpointTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OwnerCanGetAndUpdateProfile_AndUpdatedValuesPersistWithoutChangingIdentity()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Profile Owner Business");

        var initialResponse = await owner.Client.GetAsync("/api/v1/business-profile");
        Assert.Equal(HttpStatusCode.OK, initialResponse.StatusCode);
        var initial = await initialResponse.Content.ReadFromJsonAsync<BusinessProfileResponse>();
        Assert.NotNull(initial);
        Assert.Null(initial.Category);
        Assert.Null(initial.Address);
        Assert.Null(initial.Phone);
        Assert.Null(initial.Email);

        var update = ValidUpdate();
        update.Category = "Barbershop";
        update.Address = "14 Admiralty Way, Lekki Phase 1, Lagos, Nigeria";
        update.Phone = "+234 801 234 5678";
        update.Email = "contact@example.com";
        var updateResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", update);

        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<BusinessProfileResponse>();
        Assert.NotNull(updated);
        Assert.Equal(update.Name, updated.Name);
        Assert.Equal(update.Slug, updated.Slug);
        Assert.Equal(update.TimeZoneId, updated.TimeZoneId);
        Assert.Equal(update.CurrencyCode, updated.CurrencyCode);
        Assert.Equal(update.CurrencySymbol, updated.CurrencySymbol);
        Assert.Equal(update.Bio, updated.Bio);
        Assert.Equal(update.LogoUrl, updated.LogoUrl);
        Assert.Equal(update.Category, updated.Category);
        Assert.Equal(update.Address, updated.Address);
        Assert.Equal(update.Phone, updated.Phone);
        Assert.Equal(update.Email, updated.Email);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.SingleAsync(b => b.Id == owner.BusinessId);
            Assert.Equal(owner.BusinessId, business.Id);
            Assert.Equal(owner.OwnerId, business.OwnerId);
            Assert.Equal(update.Name, business.Name);
            Assert.Equal(update.Slug, business.Slug);
            Assert.Equal(update.Bio, business.Bio);
            Assert.Equal(update.LogoUrl, business.LogoUrl);
            Assert.Equal(update.Category, business.Category);
            Assert.Equal(update.Address, business.Address);
            Assert.Equal(update.Phone, business.Phone);
            Assert.Equal(update.Email, business.Email);
        }

        Assert.NotEqual(update.Email, await ReadOwnerEmailAsync(owner.OwnerId));

        var getAfterUpdate = await owner.Client.GetAsync("/api/v1/business-profile");
        Assert.Equal(HttpStatusCode.OK, getAfterUpdate.StatusCode);
        var persisted = await getAfterUpdate.Content.ReadFromJsonAsync<BusinessProfileResponse>();
        Assert.NotNull(persisted);
        Assert.Equal(update.Slug, persisted.Slug);
        Assert.Equal(update.Email, persisted.Email);
    }

    [Fact]
    public async Task OmittedContactFieldsPreserveValues_AndExplicitNullClearsThem()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Contact Compatibility Business");
        var stored = ValidUpdate();
        stored.Category = "Beauty Salon";
        stored.Address = "1 Marina Road";
        stored.Phone = "+1 (555) 234-8901";
        stored.Email = "contact@example.com";

        var storeResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", stored);
        Assert.Equal(HttpStatusCode.OK, storeResponse.StatusCode);

        var legacyUpdate = ValidUpdate();
        var legacyUpdatePayload = new
        {
            name = legacyUpdate.Name,
            slug = legacyUpdate.Slug,
            timeZoneId = legacyUpdate.TimeZoneId,
            currencyCode = legacyUpdate.CurrencyCode,
            currencySymbol = legacyUpdate.CurrencySymbol,
            bio = legacyUpdate.Bio,
            logoUrl = legacyUpdate.LogoUrl
        };
        var omittedResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", legacyUpdatePayload);
        Assert.Equal(HttpStatusCode.OK, omittedResponse.StatusCode);
        var preserved = await omittedResponse.Content.ReadFromJsonAsync<BusinessProfileResponse>();
        Assert.NotNull(preserved);
        Assert.Equal(stored.Category, preserved.Category);
        Assert.Equal(stored.Address, preserved.Address);
        Assert.Equal(stored.Phone, preserved.Phone);
        Assert.Equal(stored.Email, preserved.Email);

        var clearResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", new
        {
            name = legacyUpdate.Name,
            slug = legacyUpdate.Slug,
            timeZoneId = legacyUpdate.TimeZoneId,
            currencyCode = legacyUpdate.CurrencyCode,
            currencySymbol = legacyUpdate.CurrencySymbol,
            bio = legacyUpdate.Bio,
            logoUrl = legacyUpdate.LogoUrl,
            category = (string?)null,
            address = (string?)null,
            phone = (string?)null,
            email = (string?)null
        });

        Assert.Equal(HttpStatusCode.OK, clearResponse.StatusCode);
        var cleared = await clearResponse.Content.ReadFromJsonAsync<BusinessProfileResponse>();
        Assert.NotNull(cleared);
        Assert.Null(cleared.Category);
        Assert.Null(cleared.Address);
        Assert.Null(cleared.Phone);
        Assert.Null(cleared.Email);
    }

    [Fact]
    public async Task InvalidContactInformation_Returns400_AndLeavesExistingProfileUnchanged()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Invalid Contact Business");
        var stored = ValidUpdate();
        stored.Category = "Barbershop";
        stored.Address = "1 Main Street";
        stored.Phone = "+234 801 234 5678";
        stored.Email = "contact@example.com";
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutAsJsonAsync("/api/v1/business-profile", stored)).StatusCode);

        var invalidRequests = new[]
        {
            ("category", new Func<UpdateBusinessProfileRequest, UpdateBusinessProfileRequest>(request => { request.Category = new string('a', 101); return request; })),
            ("address", new Func<UpdateBusinessProfileRequest, UpdateBusinessProfileRequest>(request => { request.Address = new string('a', 501); return request; })),
            ("phone", new Func<UpdateBusinessProfileRequest, UpdateBusinessProfileRequest>(request => { request.Phone = "123"; return request; })),
            ("email", new Func<UpdateBusinessProfileRequest, UpdateBusinessProfileRequest>(request => { request.Email = "not-an-email"; return request; }))
        };

        foreach (var (field, createInvalidRequest) in invalidRequests)
        {
            var invalidResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", createInvalidRequest(ValidUpdate()));
            Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
            var problem = await invalidResponse.Content.ReadFromJsonAsync<ValidationProblemDetails>();
            Assert.NotNull(problem);
            Assert.Contains(field, problem.Errors.Keys);

            var unchanged = await ReadBusinessAsync(owner.BusinessId);
            Assert.Equal(stored.Category, unchanged.Category);
            Assert.Equal(stored.Address, unchanged.Address);
            Assert.Equal(stored.Phone, unchanged.Phone);
            Assert.Equal(stored.Email, unchanged.Email);
        }
    }

    [Fact]
    public async Task InvalidTimezone_Returns400_AndLeavesExistingProfileUnchanged()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Invalid Timezone Business");
        var before = await ReadBusinessAsync(owner.BusinessId);

        var update = ValidUpdate();
        update.TimeZoneId = "Eastern Standard Time";
        var response = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", update);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains("timeZoneId", problem.Errors.Keys);

        var after = await ReadBusinessAsync(owner.BusinessId);
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.Slug, after.Slug);
        Assert.Equal(before.TimeZoneId, after.TimeZoneId);
        Assert.Equal(before.CurrencyCode, after.CurrencyCode);
        Assert.Equal(before.CurrencySymbol, after.CurrencySymbol);
    }

    [Fact]
    public async Task InvalidCurrencyPair_Returns400_AndLeavesBothCurrencyFieldsUnchanged()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Currency Profile Business");
        var before = await ReadBusinessAsync(owner.BusinessId);
        var update = ValidUpdate();
        update.CurrencyCode = null;
        update.CurrencySymbol = null;

        var response = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", update);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var after = await ReadBusinessAsync(owner.BusinessId);
        Assert.Equal(before.CurrencyCode, after.CurrencyCode);
        Assert.Equal(before.CurrencySymbol, after.CurrencySymbol);
    }

    [Fact]
    public async Task InvalidSlug_Returns400_AndDuplicateSlug_Returns409()
    {
        var firstOwner = await CreateAuthenticatedOwnerAsync("First Slug Business");
        var secondOwner = await CreateAuthenticatedOwnerAsync("Second Slug Business");

        var invalid = ValidUpdate();
        invalid.Slug = "Not A Slug";
        var invalidResponse = await firstOwner.Client.PutAsJsonAsync("/api/v1/business-profile", invalid);
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        var secondProfile = await secondOwner.Client.GetFromJsonAsync<BusinessProfileResponse>("/api/v1/business-profile");
        Assert.NotNull(secondProfile);
        var duplicate = ValidUpdate();
        duplicate.Slug = secondProfile.Slug;
        var duplicateResponse = await firstOwner.Client.PutAsJsonAsync("/api/v1/business-profile", duplicate);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var ownSlug = await firstOwner.Client.GetFromJsonAsync<BusinessProfileResponse>("/api/v1/business-profile");
        Assert.NotNull(ownSlug);
        var retain = ValidUpdate();
        retain.Slug = ownSlug.Slug;
        var retainResponse = await firstOwner.Client.PutAsJsonAsync("/api/v1/business-profile", retain);
        Assert.Equal(HttpStatusCode.OK, retainResponse.StatusCode);
    }

    [Fact]
    public async Task ClientSuppliedBusinessId_Returns400_AndDeactivatedBusinessCanReadButCannotUpdate()
    {
        var owner = await CreateAuthenticatedOwnerAsync("Security Profile Business");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.SingleAsync(b => b.Id == owner.BusinessId);
            business.IsActive = false;
            await db.SaveChangesAsync();
        }

        var getResponse = await owner.Client.GetAsync("/api/v1/business-profile");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var blockedUpdate = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", ValidUpdate());
        Assert.Equal(HttpStatusCode.Forbidden, blockedUpdate.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var business = await db.Businesses.SingleAsync(b => b.Id == owner.BusinessId);
            business.IsActive = true;
            await db.SaveChangesAsync();
        }

        var overpostResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", new
        {
            name = "Attempted Overpost",
            slug = "attempted-overpost",
            timeZoneId = "Africa/Lagos",
            currencyCode = "USD",
            currencySymbol = "$",
            businessId = Guid.NewGuid()
        });
        Assert.Equal(HttpStatusCode.BadRequest, overpostResponse.StatusCode);

        var ownerIdOverpostResponse = await owner.Client.PutAsJsonAsync("/api/v1/business-profile", new
        {
            name = "Owner ID Attempt",
            slug = "owner-id-attempt",
            timeZoneId = "Africa/Lagos",
            currencyCode = "USD",
            currencySymbol = "$",
            ownerId = "attacker-controlled-owner-id"
        });
        Assert.Equal(HttpStatusCode.OK, ownerIdOverpostResponse.StatusCode);

        Assert.Equal(owner.OwnerId, await ReadOwnerIdAsync(owner.BusinessId));
    }

    [Fact]
    public async Task UnauthenticatedGet_Returns401()
    {
        using var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());

        var response = await client.GetAsync("/api/v1/business-profile");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminAccess_Returns403()
    {
        var email = $"profile_admin_{Guid.NewGuid():N}@example.com";
        const string password = "AdminPassword123!";

        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole("Admin"));
                Assert.True(roleResult.Succeeded);
            }

            var user = new ApplicationUser { UserName = email, Email = email };
            var userResult = await userManager.CreateAsync(user, password);
            Assert.True(userResult.Succeeded);
            var addRoleResult = await userManager.AddToRoleAsync(user, "Admin");
            Assert.True(addRoleResult.Succeeded);
        }

        var client = CreateClientWithUniqueIp();
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var authCookie = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(authCookie);
        client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Identity.Application={authCookie}");

        var response = await client.GetAsync("/api/v1/business-profile");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<(HttpClient Client, string AuthCookie, Guid BusinessId, string OwnerId)> CreateAuthenticatedOwnerAsync(string businessName)
    {
        var client = CreateClientWithUniqueIp();
        var email = $"profile_owner_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";

        var registerResponse = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest
        {
            Email = email,
            Password = password,
            BusinessName = businessName
        });
        Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = email,
            Password = password
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var authCookie = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(authCookie);
        client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Identity.Application={authCookie}");

        var meResponse = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.Content.ReadFromJsonAsync<AuthMeResponse>();
        Assert.NotNull(me);
        Assert.NotNull(me.BusinessId);

        return (client, authCookie, me.BusinessId.Value, me.Id);
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.90.{octet3}.{octet4}");
        return client;
    }

    private async Task<BusinessProfileResponse> ReadBusinessAsync(Guid businessId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await db.Businesses.SingleAsync(b => b.Id == businessId);
        return new BusinessProfileResponse
        {
            Name = business.Name,
            Slug = business.Slug,
            TimeZoneId = business.TimeZoneId,
            CurrencyCode = business.CurrencyCode,
            CurrencySymbol = business.CurrencySymbol,
            Bio = business.Bio,
            LogoUrl = business.LogoUrl,
            Category = business.Category,
            Address = business.Address,
            Phone = business.Phone,
            Email = business.Email
        };
    }

    private async Task<string?> ReadOwnerEmailAsync(string ownerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var owner = await db.Users.SingleAsync(user => user.Id == ownerId);
        return owner.Email;
    }

    private async Task<string> ReadOwnerIdAsync(Guid businessId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await db.Businesses.SingleAsync(b => b.Id == businessId);
        return business.OwnerId;
    }

    private static UpdateBusinessProfileRequest ValidUpdate() => new()
    {
        Name = "Updated Profile Name",
        Slug = $"updated-profile-{Guid.NewGuid():N}",
        TimeZoneId = "Africa/Lagos",
        CurrencyCode = "NGN",
        CurrencySymbol = "₦",
        Bio = "Updated profile bio",
        LogoUrl = "https://example.com/logo.png"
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
