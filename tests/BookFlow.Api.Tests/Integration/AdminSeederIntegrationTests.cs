using System.Net;
using System.Net.Http.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class BookFlowAdminSeederTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_Test_AdminSeed_{Guid.NewGuid():N}";
    public string ConnectionString => $"Server=(localdb)\\mssqllocaldb;Database={_dbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

    public const string DefaultAdminEmail = "admin-test@bookflow.local";
    public const string DefaultAdminPassword = "AdminSecurePassword123!";

    public string? SeedEmail { get; set; } = DefaultAdminEmail;
    public string? SeedPassword { get; set; } = DefaultAdminPassword;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var inMemory = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString,
                ["AdminSeed:Email"] = SeedEmail,
                ["AdminSeed:Password"] = SeedPassword
            };
            config.AddInMemoryCollection(inMemory);
        });

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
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
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        await using var dbContext = new BookFlowDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();
    }

    public new async Task DisposeAsync()
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        await using var dbContext = new BookFlowDbContext(options);
        await dbContext.Database.EnsureDeletedAsync();
        await base.DisposeAsync();
    }
}

public class AdminSeederIntegrationTests : IClassFixture<BookFlowAdminSeederTestFactory>
{
    private readonly BookFlowAdminSeederTestFactory _factory;
    private static int _ipCounter = 1;

    public AdminSeederIntegrationTests(BookFlowAdminSeederTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientWithUniqueIp()
    {
        var client = _factory.CreateDefaultClient(new TestCsrfClientHandler());
        var octet3 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        var octet4 = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.80.{octet3}.{octet4}");
        return client;
    }

    [Fact]
    public async Task InitialStartup_WhenConfigured_ProvisionsExactlyOneAdminUserInAdminRole()
    {
        // Arrange & Act: Accessing the client triggers host startup and the AdminStartupProvisioningHostedService
        var client = CreateClientWithUniqueIp();
        var meResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        // Assert: Verify database contents directly
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        // Assert roles exist
        Assert.True(await roleManager.RoleExistsAsync(AuthService.AdminRole));
        Assert.True(await roleManager.RoleExistsAsync(AuthService.OwnerRole));

        // Assert admin user was created
        var adminUser = await userManager.FindByEmailAsync(BookFlowAdminSeederTestFactory.DefaultAdminEmail);
        Assert.NotNull(adminUser);

        // Assert user has Admin role
        var roles = await userManager.GetRolesAsync(adminUser);
        Assert.Contains(AuthService.AdminRole, roles);
    }

    [Fact]
    public async Task ConcurrentStartup_FiveSimultaneousInvocations_ResultsInExactlyOneAdminWithoutDeadlock()
    {
        // Arrange: Spin up an independent isolated database on SQL Server (LocalDB) to test sp_getapplock concurrency
        var uniqueDb = $"BookFlow_Test_AdminConc_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={uniqueDb};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

        var dbOptions = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(connStr)
            .Options;

        await using (var initDb = new BookFlowDbContext(dbOptions))
        {
            await initDb.Database.EnsureCreatedAsync();
        }

        try
        {
            const string concurrentEmail = "admin-concurrent@bookflow.local";
            const string concurrentPassword = "ConcurrentSecurePassword123!";

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AdminSeed:Email"] = concurrentEmail,
                    ["AdminSeed:Password"] = concurrentPassword
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging(b => b.AddConsole());
            services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer(connStr));
            services.AddIdentityCore<ApplicationUser>(opt =>
            {
                opt.Password.RequireDigit = true;
                opt.Password.RequireLowercase = true;
                opt.Password.RequireNonAlphanumeric = true;
                opt.Password.RequireUppercase = true;
                opt.Password.RequiredLength = 6;
                opt.User.RequireUniqueEmail = true;
            })
            .AddRoles<IdentityRole>()
            .AddRoleManager<RoleManager<IdentityRole>>()
            .AddEntityFrameworkStores<BookFlowDbContext>();

            services.AddSingleton<IConfiguration>(config);
            services.AddScoped<IAdminSeeder, AdminSeeder>();

            var serviceProvider = services.BuildServiceProvider();

            // Act: 5 simultaneous tasks synchronize via Barrier and compete for the SQL Server application lock
            var barrier = new Barrier(5);
            var tasks = Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
            {
                barrier.SignalAndWait();
                using var scope = serviceProvider.CreateScope();
                var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();
                await seeder.SeedAsync();
            })).ToArray();

            // Await all 5 tasks; assert zero unhandled exceptions or deadlocks
            await Task.WhenAll(tasks);

            // Assert: Exactly one administrator user exists in the database
            await using (var verifyDb = new BookFlowDbContext(dbOptions))
            {
                var users = await verifyDb.Users.ToListAsync();
                Assert.Single(users);
                Assert.Equal(concurrentEmail, users[0].Email);

                var adminRole = await verifyDb.Roles.FirstOrDefaultAsync(r => r.Name == AuthService.AdminRole);
                Assert.NotNull(adminRole);

                var userRoles = await verifyDb.UserRoles.Where(ur => ur.RoleId == adminRole.Id).ToListAsync();
                Assert.Single(userRoles);
                Assert.Equal(users[0].Id, userRoles[0].UserId);

                var ownerRole = await verifyDb.Roles.FirstOrDefaultAsync(r => r.Name == AuthService.OwnerRole);
                Assert.NotNull(ownerRole);
            }
        }
        finally
        {
            await using var cleanupDb = new BookFlowDbContext(dbOptions);
            await cleanupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task SubsequentStartup_SkipsCreation_AndNeverResetsChangedPassword()
    {
        // Arrange: Create fresh isolated database
        var uniqueDb = $"BookFlow_Test_AdminIdemp_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={uniqueDb};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

        var dbOptions = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(connStr)
            .Options;

        await using (var initDb = new BookFlowDbContext(dbOptions))
        {
            await initDb.Database.EnsureCreatedAsync();
        }

        try
        {
            const string email = "admin-idempotent@bookflow.local";
            const string initialPassword = "InitialPassword123!";
            const string newPassword = "NewRotatedPassword456!";

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AdminSeed:Email"] = email,
                    ["AdminSeed:Password"] = initialPassword
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging(b => b.AddConsole());
            services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer(connStr));
            services.AddIdentityCore<ApplicationUser>(opt =>
            {
                opt.Password.RequireDigit = true;
                opt.Password.RequireLowercase = true;
                opt.Password.RequireNonAlphanumeric = true;
                opt.Password.RequireUppercase = true;
                opt.Password.RequiredLength = 6;
                opt.User.RequireUniqueEmail = true;
            })
            .AddRoles<IdentityRole>()
            .AddRoleManager<RoleManager<IdentityRole>>()
            .AddEntityFrameworkStores<BookFlowDbContext>();

            services.AddSingleton<IConfiguration>(config);
            services.AddScoped<IAdminSeeder, AdminSeeder>();

            var serviceProvider = services.BuildServiceProvider();

            // Step 1: Run seeder initial provisioning
            using (var scope = serviceProvider.CreateScope())
            {
                var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();
                await seeder.SeedAsync();
            }

            // Step 2: Change the admin password
            using (var scope = serviceProvider.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var adminUser = await userManager.FindByEmailAsync(email);
                Assert.NotNull(adminUser);

                var changeResult = await userManager.ChangePasswordAsync(adminUser, initialPassword, newPassword);
                Assert.True(changeResult.Succeeded);
            }

            // Step 3: Run the seeder AGAIN (with the old initial bootstrap password still in config)
            using (var scope = serviceProvider.CreateScope())
            {
                var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();
                await seeder.SeedAsync();
            }

            // Step 4: Verify the user count is still 1 and the new password was NOT reset
            using (var scope = serviceProvider.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var dbContext = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();

                Assert.Single(await dbContext.Users.ToListAsync());

                var adminUser = await userManager.FindByEmailAsync(email);
                Assert.NotNull(adminUser);

                // Initial password must NOT work
                Assert.False(await userManager.CheckPasswordAsync(adminUser, initialPassword));

                // Rotated password must STILL work
                Assert.True(await userManager.CheckPasswordAsync(adminUser, newPassword));
            }
        }
        finally
        {
            await using var cleanupDb = new BookFlowDbContext(dbOptions);
            await cleanupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task AuthenticationIntegration_SeededAdmin_CanLoginAndMeEndpointReportsAdminRoleAndNullBusinessId()
    {
        // Arrange
        var client = CreateClientWithUniqueIp();

        var loginRequest = new LoginRequest
        {
            Email = BookFlowAdminSeederTestFactory.DefaultAdminEmail,
            Password = BookFlowAdminSeederTestFactory.DefaultAdminPassword
        };

        // Act 1: Authenticate via POST /api/v1/auth/login
        var loginResponse = await client.PostAsJsonAsync("/api/v1/auth/login", loginRequest);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var cookieValue = ExtractCookieValue(loginResponse, ".AspNetCore.Identity.Application");
        Assert.NotNull(cookieValue);

        // Act 2: Call GET /api/v1/auth/me with the issued session cookie
        var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Add("Cookie", $".AspNetCore.Identity.Application={cookieValue}");

        var meResponse = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        var meData = await meResponse.Content.ReadFromJsonAsync<AuthMeResponse>();
        Assert.NotNull(meData);
        Assert.Equal(BookFlowAdminSeederTestFactory.DefaultAdminEmail, meData.Email);
        Assert.Equal(AuthService.AdminRole, meData.Role);
        Assert.Null(meData.BusinessId);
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
    public async Task MissingConfiguration_WhenNeitherEmailNorPasswordProvided_SkipsSilentlyWithoutCreatingInsecureAccount()
    {
        var uniqueDb = $"BookFlow_Test_AdminEmptyConfig_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={uniqueDb};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

        var dbOptions = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(connStr)
            .Options;

        await using (var initDb = new BookFlowDbContext(dbOptions))
        {
            await initDb.Database.EnsureCreatedAsync();
        }

        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();

            var services = new ServiceCollection();
            services.AddLogging(b => b.AddConsole());
            services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer(connStr));
            services.AddIdentityCore<ApplicationUser>()
                .AddRoles<IdentityRole>()
                .AddRoleManager<RoleManager<IdentityRole>>()
                .AddEntityFrameworkStores<BookFlowDbContext>();

            services.AddSingleton<IConfiguration>(config);
            services.AddScoped<IAdminSeeder, AdminSeeder>();

            var serviceProvider = services.BuildServiceProvider();

            using var scope = serviceProvider.CreateScope();
            var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();

            // Act: Must not throw
            await seeder.SeedAsync();

            // Assert: No users were created
            await using var verifyDb = new BookFlowDbContext(dbOptions);
            Assert.Empty(await verifyDb.Users.ToListAsync());
        }
        finally
        {
            await using var cleanupDb = new BookFlowDbContext(dbOptions);
            await cleanupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task AmbiguousConfiguration_WhenOnlyEmailProvided_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSeed:Email"] = "admin@bookflow.test"
                // Password omitted
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer("Server=dummy;Database=dummy;"));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddRoleManager<RoleManager<IdentityRole>>()
            .AddEntityFrameworkStores<BookFlowDbContext>();

        services.AddSingleton<IConfiguration>(config);
        services.AddScoped<IAdminSeeder, AdminSeeder>();

        var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync());
        Assert.Contains("ambiguous", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AmbiguousConfiguration_WhenOnlyPasswordProvided_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Email omitted
                ["AdminSeed:Password"] = "SecretPassword123!"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer("Server=dummy;Database=dummy;"));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddRoleManager<RoleManager<IdentityRole>>()
            .AddEntityFrameworkStores<BookFlowDbContext>();

        services.AddSingleton<IConfiguration>(config);
        services.AddScoped<IAdminSeeder, AdminSeeder>();

        var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync());
        Assert.Contains("ambiguous", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidEmailFormat_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSeed:Email"] = "not-a-valid-email",
                ["AdminSeed:Password"] = "SecretPassword123!"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<BookFlowDbContext>(opt => opt.UseSqlServer("Server=dummy;Database=dummy;"));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddRoleManager<RoleManager<IdentityRole>>()
            .AddEntityFrameworkStores<BookFlowDbContext>();

        services.AddSingleton<IConfiguration>(config);
        services.AddScoped<IAdminSeeder, AdminSeeder>();

        var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IAdminSeeder>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync());
        Assert.Contains("not a valid email", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
