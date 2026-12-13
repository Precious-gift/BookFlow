using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class CustomerDirectoryTests(BookFlowAuthTestFactory factory) : IClassFixture<BookFlowAuthTestFactory>
{
    private const string Route = "/api/v1/customers";
    private static int ip;

    [Fact]
    public async Task TenantPrivacyOrderingAndPagination()
    {
        var a = await Owner();
        var b = await Owner();
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            db.Customers.AddRange(
                new Customer { Id = first, BusinessId = a.Id, Name = "Alice", NormalizedPhone = "invalid-original", IsPhoneValid = false, Notes = "private-a-secret" },
                new Customer { Id = second, BusinessId = a.Id, Name = "Alice", NormalizedPhone = "+15550000002", IsPhoneValid = true, Email = "alice@example.com" },
                new Customer { Id = Guid.NewGuid(), BusinessId = b.Id, Name = "other-tenant-secret", NormalizedPhone = "+15550000003", IsPhoneValid = true, Notes = "private-b-secret" });
            await db.SaveChangesAsync();
        }
        var response = await a.Client.GetAsync(Route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("other-tenant-secret", raw);
        Assert.DoesNotContain("+15550000003", raw);
        Assert.DoesNotContain("private-", raw);
        Assert.DoesNotContain("notes", raw, StringComparison.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        Assert.Equal(4, root.EnumerateObject().Count());
        Assert.Equal(2, root.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, root.GetProperty("page").GetInt32());
        Assert.Equal(50, root.GetProperty("pageSize").GetInt32());
        var items = root.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal(first, items[0].GetProperty("id").GetGuid());
        Assert.Equal(second, items[1].GetProperty("id").GetGuid());
        Assert.Equal(5, items[0].EnumerateObject().Count());
        Assert.Equal("invalid-original", items[0].GetProperty("normalizedPhone").GetString());
        Assert.False(items[0].GetProperty("isPhoneValid").GetBoolean());
        Assert.True(items[1].GetProperty("isPhoneValid").GetBoolean());
        Assert.Equal("+15550000002", items[1].GetProperty("normalizedPhone").GetString());
        var page = await a.Client.GetFromJsonAsync<JsonElement>(Route + "?page=2&pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(second, page.GetProperty("items")[0].GetProperty("id").GetGuid());
        var beyond = await a.Client.GetFromJsonAsync<JsonElement>(Route + "?page=2147483647&pageSize=100");
        Assert.Equal(2, beyond.GetProperty("totalCount").GetInt32());
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
    }

    [Theory]
    [InlineData("?page=0", HttpStatusCode.BadRequest)]
    [InlineData("?page=-1", HttpStatusCode.BadRequest)]
    [InlineData("?pageSize=0", HttpStatusCode.BadRequest)]
    [InlineData("?pageSize=-1", HttpStatusCode.BadRequest)]
    [InlineData("?pageSize=101", HttpStatusCode.BadRequest)]
    [InlineData("?pageSize=100", HttpStatusCode.OK)]
    [InlineData("?page=abc", HttpStatusCode.BadRequest)]
    [InlineData("?businessId=123", HttpStatusCode.BadRequest)]
    [InlineData("?tenantId=123", HttpStatusCode.BadRequest)]
    [InlineData("?ownerId=123", HttpStatusCode.BadRequest)]
    public async Task Validation(string query, HttpStatusCode expected)
    {
        var owner = await Owner();
        Assert.Equal(expected, (await owner.Client.GetAsync(Route + query)).StatusCode);
    }

    [Fact]
    public async Task EmptyInactiveAndAnonymous()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
        var owner = await Owner();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == owner.Id)).IsActive = false;
        await db.SaveChangesAsync();
        var result = await owner.Client.GetFromJsonAsync<JsonElement>(Route);
        Assert.Equal(0, result.GetProperty("totalCount").GetInt32());
        Assert.Empty(result.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task AdminIsForbidden()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t41admin-{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route)).StatusCode);
    }

    [Theory]
    [InlineData("alice", "Alice")]
    [InlineData("  ALICE  ", "Alice")]
    [InlineData("MAIL@EXAMPLE", "Alice")]
    [InlineData("élod", "Élodie")]
    [InlineData("Elodie", null)]
    [InlineData("+1 (555) 000-0001", "Alice")]
    [InlineData("555.000.0001", "Alice")]
    [InlineData("234 (801) 234-5678", "Formatted")]
    [InlineData("%_[", "Literal %_[\\] text")]
    [InlineData("\\]", "Literal %_[\\] text")]
    [InlineData("invalid-text", "Invalid")]
    public async Task SearchMatchingIsLiteralTenantScopedAndSqlTranslated(string search, string? expected)
    {
        var owner = await Owner();
        var other = await Owner();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            db.Customers.AddRange(
                new Customer { BusinessId = owner.Id, Name = "Alice", Email = "MAIL@example.com", NormalizedPhone = "+15550000001", IsPhoneValid = true },
                new Customer { BusinessId = owner.Id, Name = "Élodie", NormalizedPhone = "+15550000002", IsPhoneValid = true },
                new Customer { BusinessId = owner.Id, Name = "Literal %_[\\] text", NormalizedPhone = "+15550000003", IsPhoneValid = true },
                new Customer { BusinessId = owner.Id, Name = "Formatted", NormalizedPhone = "+234 (801) 234-5678", IsPhoneValid = false },
                new Customer { BusinessId = owner.Id, Name = "Invalid", NormalizedPhone = "invalid-text", IsPhoneValid = false },
                new Customer { BusinessId = other.Id, Name = "Alice Élodie Literal %_[\\] text invalid-text Formatted", Email = "MAIL@example.com", NormalizedPhone = "+15550000001", IsPhoneValid = true });
            await db.SaveChangesAsync();
        }
        var result = await owner.Client.GetFromJsonAsync<JsonElement>(Route + "?search=" + Uri.EscapeDataString(search));
        Assert.Equal(expected == null ? 0 : 1, result.GetProperty("totalCount").GetInt32());
        var rows = result.GetProperty("items");
        Assert.Equal(expected == null ? 0 : 1, rows.GetArrayLength());
        if (expected != null) Assert.Equal(expected, rows[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task SearchCountPaginationAndEmptySearchPreserveUnfilteredBehavior()
    {
        var owner = await Owner();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            for (var i = 0; i < 5; i++) db.Customers.Add(new Customer { BusinessId = owner.Id,
                Name = i < 3 ? $"Match {i}" : $"Other {i}", NormalizedPhone = $"+1555000000{i}", IsPhoneValid = true });
            await db.SaveChangesAsync();
        }
        var filtered = await owner.Client.GetFromJsonAsync<JsonElement>(Route + "?search=match&page=2&pageSize=2");
        Assert.Equal(3, filtered.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, filtered.GetProperty("page").GetInt32());
        Assert.Equal("Match 2", filtered.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Single(filtered.GetProperty("items").EnumerateArray());
        var unfiltered = await owner.Client.GetStringAsync(Route);
        Assert.Equal(unfiltered, await owner.Client.GetStringAsync(Route + "?search=%20%20"));
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(Route + "?search=" + new string('a', 257))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync(Route + "?search=%20" + new string('a', 256) + "%20")).StatusCode);
    }

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var number = Interlocked.Increment(ref ip);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.95.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t41_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = email, Password = password, BusinessName = "Directory" })).EnsureSuccessStatusCode();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal)).Split(';')[0]);
        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        return (client, me!.BusinessId!.Value);
    }
}
