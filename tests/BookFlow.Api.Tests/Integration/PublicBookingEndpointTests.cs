using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public sealed class PublicBookingEndpointTests(BookFlowAuthTestFactory factory) : IClassFixture<BookFlowAuthTestFactory>
{
    internal static Business NewBusiness(BookFlowDbContext db)
    {
        var key = Guid.NewGuid().ToString("N");
        var business = new Business
        {
            Slug = $"public-{key}", Name = $"Studio {key}", TimeZoneId = "Africa/Lagos",
            CurrencyCode = "NGN", CurrencySymbol = "₦", Category = "Private category",
            Address = "Private address", Phone = "+2341234567890", Email = "private@example.com"
        };
        db.Users.Add(new ApplicationUser { UserName = key, Business = business });
        return business;
    }

    internal static Service AddService(Business business, string name)
    {
        var service = new Service { Name = name, DurationMinutes = 45, Price = 25.75m };
        business.Services.Add(service);
        return service;
    }

    private static string Route(Business business) => $"/api/v1/public/b/{business.Slug}";

    private static void AssertFields(JsonElement element, params string[] fields) =>
        Assert.Equal(fields.Order(), element.EnumerateObject().Select(p => p.Name).Order());

    [Theory]
    [InlineData(null, null)]
    [InlineData("A Lagos studio", "https://example.com/studio.png")]
    public async Task PublicProfile_ReturnsOnlyApprovedPublicFields(string? bio, string? logoUrl)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        business.Bio = bio;
        business.LogoUrl = logoUrl;
        await db.SaveChangesAsync();

        using var client = factory.CreateDefaultClient();
        var profile = await client.GetFromJsonAsync<JsonElement>(Route(business));
        AssertFields(profile, "name", "slug", "timeZoneId", "currencyCode", "currencySymbol", "bio", "logoUrl");
        Assert.Equal(business.Name, profile.GetProperty("name").GetString());
        Assert.Equal(business.Slug, profile.GetProperty("slug").GetString());
        Assert.Equal("Africa/Lagos", profile.GetProperty("timeZoneId").GetString());
        Assert.Equal("NGN", profile.GetProperty("currencyCode").GetString());
        Assert.Equal("₦", profile.GetProperty("currencySymbol").GetString());
        Assert.Equal(bio, profile.GetProperty("bio").GetString());
        Assert.Equal(logoUrl, profile.GetProperty("logoUrl").GetString());
    }

    [Fact]
    public async Task PublicServices_ReturnsOnlyActiveServicesForRequestedBusiness()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var other = NewBusiness(db);
        var second = AddService(business, "Treatment");
        var first = AddService(business, "Consultation");
        var hidden = AddService(business, "Retired");
        AddService(other, "Other studio service");
        await db.SaveChangesAsync();
        hidden.IsActive = false;
        await db.SaveChangesAsync();

        using var client = factory.CreateDefaultClient();
        var services = await client.GetFromJsonAsync<JsonElement[]>(Route(business) + $"/services?businessId={other.Id}");
        Assert.NotNull(services);
        Assert.Equal(new[] { first.Id, second.Id }, services.Select(s => s.GetProperty("id").GetGuid()));
        foreach (var (item, expected) in services.Zip(new[] { first, second }))
        {
            AssertFields(item, "id", "name", "durationMinutes", "price");
            Assert.Equal(expected.Name, item.GetProperty("name").GetString());
            Assert.Equal(45, item.GetProperty("durationMinutes").GetInt32());
            Assert.Equal(25.75m, item.GetProperty("price").GetDecimal());
        }
        var profile = await client.GetFromJsonAsync<JsonElement>(Route(other));
        Assert.Equal(other.Name, profile.GetProperty("name").GetString());
    }

    [Fact]
    public async Task EmptyCatalogReflectsServiceActivationChanges()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var route = Route(business) + "/services";
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(route))!);

        var service = AddService(business, "Consultation");
        await db.SaveChangesAsync();
        foreach (var active in new[] { true, false, true })
        {
            service.IsActive = active;
            await db.SaveChangesAsync();
            var items = await client.GetFromJsonAsync<JsonElement[]>(route);
            Assert.Equal(active ? new[] { service.Id } : Array.Empty<Guid>(), items!.Select(s => s.GetProperty("id").GetGuid()));
        }
    }

    [Fact]
    public async Task DeactivatedBusiness_Returns404ForPublicProfileAndServices()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Consultation");
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var route = Route(business);
        async Task AssertVisible()
        {
            var profile = await client.GetFromJsonAsync<JsonElement>(route);
            Assert.Equal(business.Slug, profile.GetProperty("slug").GetString());
            var items = await client.GetFromJsonAsync<JsonElement[]>(route + "/services");
            Assert.Equal(service.Id, Assert.Single(items!).GetProperty("id").GetGuid());
        }

        await AssertVisible();
        business.IsActive = false;
        await db.SaveChangesAsync();
        foreach (var suffix in new[] { "", "/services" })
        {
            foreach (var path in new[] { route, "/api/v1/public/b/missing", route.ToUpperInvariant() })
            {
                using var response = await client.GetAsync(path + suffix);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
                var error = await response.Content.ReadFromJsonAsync<JsonElement>();
                AssertFields(error, "status", "type", "title", "detail", "traceId", "instance");
                Assert.Equal(404, error.GetProperty("status").GetInt32());
                Assert.Equal("Not Found", error.GetProperty("title").GetString());
                Assert.Equal("The requested business was not found.", error.GetProperty("detail").GetString());
                Assert.Equal(path + suffix, error.GetProperty("instance").GetString());
            }
        }
        business.IsActive = true;
        await db.SaveChangesAsync();
        await AssertVisible();
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Admin")]
    public async Task AuthenticatedReadersReceiveTheGuestView(string role)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var target = NewBusiness(db);
        var targetService = AddService(target, "Public service");
        await db.SaveChangesAsync();

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(role))
            Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
        var email = $"reader-{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        var reader = new ApplicationUser { UserName = email, Email = email };
        Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(reader, role)).Succeeded);
        Business? own = null;
        if (role == "Owner")
        {
            own = new Business { OwnerId = reader.Id, Name = "Reader studio", Slug = "reader-studio",
                TimeZoneId = "UTC", CurrencyCode = "USD", CurrencySymbol = "$" };
            AddService(own, "Reader service");
            db.Businesses.Add(own);
            await db.SaveChangesAsync();
        }

        using var authenticated = factory.CreateDefaultClient(new TestCsrfClientHandler());
        using var login = await authenticated.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        authenticated.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        using var guest = factory.CreateDefaultClient();

        async Task AssertGuestView()
        {
            var me = await authenticated.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
            Assert.Equal(role, me!.Role);
            Assert.Equal(own?.Id, me.BusinessId);
            foreach (var suffix in new[] { "", "/services",
                $"/services/{targetService.Id}/availability?startDate=2099-01-01&endDate=2099-01-01" })
            {
                var route = Route(target) + suffix;
                Assert.Equal(await guest.GetStringAsync(route), await authenticated.GetStringAsync(route));
            }
        }

        await AssertGuestView();
        if (own != null)
        {
            own.IsActive = false;
            await db.SaveChangesAsync();
            await AssertGuestView();
        }
    }
}
