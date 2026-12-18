using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class AdminBusinessDirectoryTests(AdminMetricsFactory factory) : IClassFixture<AdminMetricsFactory>
{
    private const string Route = "/api/v1/admin/businesses";
    private const string Password = "SecurePassword123!";

    [Fact]
    public async Task DirectoryContractAuthorizationSearchPaginationSqlAndEtag()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        if (!await roles.RoleExistsAsync("Owner")) Assert.True((await roles.CreateAsync(new IdentityRole("Owner"))).Succeeded);
        var adminEmail = $"admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { UserName = adminEmail, Email = adminEmail };
        Assert.True((await users.CreateAsync(admin, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        var client = await Login(adminEmail);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
        var initial = await Read(client, "?searchTerm=missing");
        Assert.Equal(0, initial.GetProperty("totalCount").GetInt32());
        Assert.Empty(initial.GetProperty("items").EnumerateArray());
        var alpha = await Add("Alpha", "alpha", true);
        var beta = await Add("Beta", "beta-slug", false);
        var duplicate1 = await Add("Twin", "twin-one", true);
        var duplicate2 = await Add("Twin", "twin-two", true);
        await Add("Literal %_[ text", "literal-wild", false);
        var owner = await Login(alpha.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(Route)).StatusCode);

        factory.Commands.Clear();
        var match = await Read(client, "?searchTerm=alp");
        Assert.Equal(1, match.GetProperty("totalCount").GetInt32());
        Assert.Equal(alpha.Id, Assert.Single(match.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var sql = factory.Commands.ToArray();
        Assert.Contains(sql, s => s.Contains("COUNT(") && s.Contains("WHERE") && s.Contains("Businesses"));
        Assert.Contains(sql, s => s.Contains("ORDER BY") && s.Contains("OFFSET") && s.Contains("WHERE") && s.Contains("AspNetUsers"));
        Assert.Equal(beta.Id, (await Read(client, "?searchTerm=SLUG")).GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(alpha.Id, (await Read(client, "?searchTerm=%20ALP%20")).GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(1, (await Read(client, "?searchTerm=%25_%5B")).GetProperty("totalCount").GetInt32());
        Assert.Equal(3, (await Read(client, "?status=active")).GetProperty("totalCount").GetInt32());
        Assert.Equal(2, (await Read(client, "?status=Inactive")).GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await Read(client, "?searchTerm=alp&status=Inactive")).GetProperty("totalCount").GetInt32());
        Assert.Equal(1, (await Read(client, "?searchTerm=alp&status=Active")).GetProperty("totalCount").GetInt32());
        var all = await Read(client, "?searchTerm=%20%20");
        Assert.Equal(5, all.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, all.GetProperty("page").GetInt32());
        Assert.Equal(50, all.GetProperty("pageSize").GetInt32());
        Assert.Equal(new[] { "items", "page", "pageSize", "totalCount" }, all.EnumerateObject().Select(x => x.Name).Order().ToArray());
        var item = all.GetProperty("items")[0];
        Assert.Equal(new[] { "id", "isActive", "name", "ownerEmail", "slug" }, item.EnumerateObject().Select(x => x.Name).Order().ToArray());
        Assert.Equal(alpha.Email, item.GetProperty("ownerEmail").GetString());
        Assert.DoesNotContain("private-secret", all.ToString());
        var twins = await Read(client, "?searchTerm=twin&pageSize=1&page=2");
        Assert.Equal(2, twins.GetProperty("totalCount").GetInt32());
        Assert.Equal(new[] { duplicate1.Id, duplicate2.Id }.OrderBy(id => new System.Data.SqlTypes.SqlGuid(id)).Last(), twins.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Empty((await Read(client, "?page=2147483647&pageSize=100")).GetProperty("items").EnumerateArray());
        foreach (var query in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=abc", "?status=unknown", "?status=" })
        {
            var invalid = await client.GetAsync(Route + query);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType!.MediaType);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Route + "?pageSize=100")).StatusCode);
        var response = await client.GetAsync(Route + "?searchTerm=alp");
        var tag = response.Headers.ETag!;
        Assert.False(tag.IsWeak);
        Assert.Matches("^\"[0-9A-F]{64}\"$", tag.Tag);
        Assert.Equal(tag, (await client.GetAsync(Route + "?searchTerm=%20ALP%20")).Headers.ETag);
        (await db.Businesses.SingleAsync(b => b.Id == alpha.Id)).Name = "Alpine";
        await db.SaveChangesAsync();
        Assert.NotEqual(tag, (await client.GetAsync(Route + "?searchTerm=alp")).Headers.ETag);

        async Task<(Guid Id, string Email)> Add(string name, string slug, bool active)
        {
            var email = $"{slug}-{Guid.NewGuid():N}@example.com";
            var user = new ApplicationUser { UserName = email, Email = email };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, "Owner")).Succeeded);
            var business = new Business { Id = Guid.NewGuid(), OwnerId = user.Id, Name = name, Slug = slug, IsActive = active,
                TimeZoneId = "UTC", CurrencyCode = "USD", CurrencySymbol = "$", Email = "contact@example.com", Bio = "private-secret" };
            db.Businesses.Add(business);
            await db.SaveChangesAsync();
            return (business.Id, email);
        }
    }

    private static async Task<JsonElement> Read(HttpClient client, string query) => await client.GetFromJsonAsync<JsonElement>(Route + query);
    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        return client;
    }
}
