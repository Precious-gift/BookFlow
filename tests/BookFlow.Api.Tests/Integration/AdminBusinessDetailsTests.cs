using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class AdminBusinessDetailsTests(AdminMetricsFactory factory) : IClassFixture<AdminMetricsFactory>
{
    [Fact]
    public async Task DetailsStatusAndActivationEnforcement()
    {
        const string password = "SecurePassword123!";
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var adminEmail = $"admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { UserName = adminEmail, Email = adminEmail };
        Assert.True((await users.CreateAsync(admin, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        var ownerEmail = $"owner-{Guid.NewGuid():N}@example.com";
        var registration = factory.CreateDefaultClient(new TestCsrfClientHandler());
        (await registration.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = ownerEmail, Password = password, BusinessName = "T52 Business" })).EnsureSuccessStatusCode();
        var owner = await Login(ownerEmail);
        var client = await Login(adminEmail);
        var me = await owner.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        var id = me!.BusinessId!.Value;
        var route = $"/api/v1/admin/businesses/{id}";
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await db.Businesses.SingleAsync(b => b.Id == id);
        business.Bio = "private-secret";
        var customer = new Customer { Id = Guid.NewGuid(), BusinessId = id, Name = "Private Customer", NormalizedPhone = "+15551234567", Notes = "private-note" };
        var service = new Service { Id = Guid.NewGuid(), BusinessId = id, Name = "Service", DurationMinutes = 30, Price = 10 };
        db.Customers.Add(customer);
        db.Services.Add(service);
        db.Appointments.Add(new Appointment { Id = Guid.NewGuid(), BusinessId = id, CustomerId = customer.Id, ServiceId = service.Id,
            ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = DateTime.UtcNow.AddDays(1), EndTime = DateTime.UtcNow.AddDays(1).AddMinutes(30),
            Status = AppointmentStatus.Pending, ServiceNameSnapshot = "Service", ServicePriceSnapshot = 10, ServiceDurationSnapshot = 30 });
        await db.SaveChangesAsync();
        var otherEmail = $"other-{Guid.NewGuid():N}@example.com";
        (await registration.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = otherEmail, Password = password, BusinessName = "Other" })).EnsureSuccessStatusCode();
        var other = await Login(otherEmail);
        var otherMe = await other.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        db.Customers.Add(new Customer { Id = Guid.NewGuid(), BusinessId = otherMe!.BusinessId!.Value, Name = "Other", NormalizedPhone = "+15551234568" });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/admin/businesses/{Guid.NewGuid()}")).StatusCode);
        factory.Commands.Clear();
        var details = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        var tag = details.Headers.ETag!.ToString();
        Assert.Matches("^\"[0-9A-F]{64}\"$", tag);
        Assert.Equal(tag, (await client.GetAsync(route)).Headers.ETag!.Tag);
        var raw = await details.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(new[] { "id", "isActive", "metrics", "name", "owner", "slug", "timeZoneId" }, json.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(ownerEmail, json.GetProperty("owner").GetProperty("email").GetString());
        Assert.Equal(me.Id, json.GetProperty("owner").GetProperty("id").GetString());
        Assert.Equal(1, json.GetProperty("metrics").GetProperty("totalCustomers").GetInt32());
        Assert.Equal(1, json.GetProperty("metrics").GetProperty("totalAppointments").GetInt32());
        Assert.DoesNotContain("private", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(factory.Commands, sql => sql.Contains("COUNT(") && sql.Contains("Customers") && sql.Contains("Appointments"));
        business.Name = "Renamed";
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(tag, new { isActive = false })).StatusCode);
        var afterBusiness = (await client.GetAsync(route)).Headers.ETag!.Tag;
        Assert.NotEqual(tag, afterBusiness);
        var ownerUser = await users.FindByIdAsync(me.Id);
        ownerUser!.Email = "changed@example.com";
        Assert.True((await users.UpdateAsync(ownerUser)).Succeeded);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(afterBusiness, new { isActive = false })).StatusCode);
        var afterEmail = (await client.GetAsync(route)).Headers.ETag!.Tag;
        Assert.NotEqual(afterBusiness, afterEmail);
        db.Customers.Add(new Customer { Id = Guid.NewGuid(), BusinessId = id, Name = "Additional", NormalizedPhone = "+15551234569" });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(afterEmail, new { isActive = false })).StatusCode);
        var afterCount = (await client.GetAsync(route)).Headers.ETag!.Tag;
        Assert.NotEqual(afterEmail, afterCount);
        db.Appointments.Add(new Appointment { Id = Guid.NewGuid(), BusinessId = id, CustomerId = customer.Id, ServiceId = service.Id,
            ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = DateTime.UtcNow.AddDays(2), EndTime = DateTime.UtcNow.AddDays(2).AddMinutes(30),
            Status = AppointmentStatus.Pending, ServiceNameSnapshot = "Service", ServicePriceSnapshot = 10, ServiceDurationSnapshot = 30 });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(afterCount, new { isActive = false })).StatusCode);
        tag = (await client.GetAsync(route)).Headers.ETag!.Tag;
        Assert.NotEqual(afterCount, tag);
        var slug = json.GetProperty("slug").GetString();
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync($"/api/v1/public/b/{slug}")).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await Put(null, new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put("W/" + tag, new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(tag, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(tag, new { isActive = "false" })).StatusCode);
        using (var forbidden = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(new { isActive = false }) })
        {
            forbidden.Headers.TryAddWithoutValidation("If-Match", tag);
            Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(forbidden)).StatusCode);
        }
        using (var missing = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/admin/businesses/{Guid.NewGuid()}/status") { Content = JsonContent.Create(new { isActive = false }) })
        {
            missing.Headers.TryAddWithoutValidation("If-Match", tag);
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(missing)).StatusCode);
        }
        using (var missingCsrf = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(new { isActive = false }) })
        {
            missingCsrf.Headers.Add("X-Test-Raw-Csrf", "true"); missingCsrf.Headers.Add("Origin", "http://localhost:3000"); missingCsrf.Headers.TryAddWithoutValidation("If-Match", tag);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(missingCsrf)).StatusCode);
        }
        using (var invalidCsrf = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(new { isActive = false }) })
        {
            invalidCsrf.Headers.Add("X-XSRF-TOKEN", "invalid"); invalidCsrf.Headers.TryAddWithoutValidation("If-Match", tag);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(invalidCsrf)).StatusCode);
        }
        var changed = await Put(tag, new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var newTag = changed.Headers.ETag!.ToString();
        Assert.NotEqual(tag, newTag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(tag, new { isActive = false })).StatusCode);
        var same = await Put(newTag, new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(newTag, same.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync($"/api/v1/public/b/{slug}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/services")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/v1/test/tenant/resource", new { name = "Blocked" })).StatusCode);
        var restored = await Put(newTag, new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync($"/api/v1/public/b/{slug}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync("/api/v1/test/tenant/resource", new { name = "Restored" })).StatusCode);
        db.ChangeTracker.Clear();
        Assert.Equal("private-secret", (await db.Businesses.SingleAsync(b => b.Id == id)).Bio);
        Assert.Equal("private-note", (await db.Customers.SingleAsync(c => c.Id == customer.Id)).Notes);
        Assert.Equal(2, await db.Appointments.CountAsync(a => a.BusinessId == id));
        var raceTag = restored.Headers.ETag!.ToString();
        var secondClient = await Login(adminEmail);
        using (var warm = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(new { isActive = true }) })
        {
            warm.Headers.TryAddWithoutValidation("If-Match", raceTag);
            (await secondClient.SendAsync(warm)).EnsureSuccessStatusCode();
        }
        var expectedVersion = (await db.Businesses.AsNoTracking().SingleAsync(b => b.Id == id)).RowVersion;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        factory.BeforeNonQuery = async command =>
        {
            if (!command.CommandText.Contains("UPDATE [b]")) return;
            Assert.Contains("[RowVersion]", command.CommandText);
            Assert.Contains(command.Parameters.Cast<System.Data.Common.DbParameter>(), p => p.Value is byte[] bytes && bytes.SequenceEqual(expectedVersion));
            if (Interlocked.Increment(ref arrivals) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        HttpResponseMessage[] race;
        try
        {
            using var second = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(new { isActive = false }) };
            second.Headers.TryAddWithoutValidation("If-Match", raceTag);
            race = await Task.WhenAll(Put(raceTag, new { isActive = false }), secondClient.SendAsync(second));
        }
        finally { factory.BeforeNonQuery = null; }
        Assert.Equal(2, arrivals);
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.PreconditionFailed }.Order(), race.Select(r => r.StatusCode).Order());
        var winner = Assert.Single(race, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(winner.Headers.ETag!.Tag, (await client.GetAsync(route)).Headers.ETag!.Tag);
        db.ChangeTracker.Clear();
        var persisted = await db.Businesses.SingleAsync(b => b.Id == id);
        Assert.False(persisted.IsActive);
        Assert.Equal("Renamed", persisted.Name);
        Assert.Equal("private-secret", persisted.Bio);

        async Task<HttpResponseMessage> Put(string? version, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, route + "/status") { Content = JsonContent.Create(body) };
            if (version != null) request.Headers.TryAddWithoutValidation("If-Match", version);
            return await client.SendAsync(request);
        }
        async Task<HttpClient> Login(string email)
        {
            var c = factory.CreateDefaultClient(new TestCsrfClientHandler());
            var login = await c.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
            login.EnsureSuccessStatusCode();
            c.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
            return c;
        }
    }
}
