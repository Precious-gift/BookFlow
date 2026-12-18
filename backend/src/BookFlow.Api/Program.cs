using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using BookFlow.Api.Formatting;
using BookFlow.Api.Logging;
using BookFlow.Api.Middleware;
using BookFlow.Api.RateLimiting;
using BookFlow.Api.Security;
using BookFlow.Api.TestEndpoints;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Serilog;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();

// Configure Kestrel Server limits: Enforce 1 MB request body limit globally
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = RequestPayloadSizeLimitMiddleware.MaxPayloadSizeBytes; // 1 MB
});

// Configure Form / Multipart request limits: Enforce 1 MB limit
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = RequestPayloadSizeLimitMiddleware.MaxPayloadSizeBytes;
    options.ValueLengthLimit = (int)RequestPayloadSizeLimitMiddleware.MaxPayloadSizeBytes;
    options.MultipartHeadersLengthLimit = 64 * 1024;
});

// Configure Forwarded Headers for safe reverse-proxy client IP extraction (ADR-0001, ADR-0003, ADR-0006)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

    // Retain default loopback trust (127.0.0.1 and ::1) based on documented deployment assumption
    // (ADR-0001 / ADR-0003: Next.js local reverse proxy runs on localhost).
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);

    options.KnownNetworks.Clear();
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Loopback, 8));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.IPv6Loopback, 128));

    var forwardedConfig = builder.Configuration
        .GetSection(ForwardedHeadersConfig.SectionName)
        .Get<ForwardedHeadersConfig>();

    if (forwardedConfig != null)
    {
        if (forwardedConfig.ForwardLimit > 0)
        {
            options.ForwardLimit = forwardedConfig.ForwardLimit;
        }

        foreach (var proxy in forwardedConfig.KnownProxies)
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }

        foreach (var network in forwardedConfig.KnownNetworks)
        {
            var parts = network.Split('/');
            if (parts.Length == 2 &&
                IPAddress.TryParse(parts[0], out var prefix) &&
                int.TryParse(parts[1], out var prefixLength))
            {
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(prefix, prefixLength));
            }
        }
    }
});

// Configure Native In-Memory Rate Limiter (ADR-0006)
builder.Services.AddRateLimiter(rateLimiterOptions =>
{
    rateLimiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    rateLimiterOptions.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/problem+json";

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }

        var traceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.30",
            Title = "Too Many Requests",
            Status = StatusCodes.Status429TooManyRequests,
            Detail = "Too many requests. Please try again later.",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["traceId"] = traceId;

        await JsonSerializer.SerializeAsync(
            context.HttpContext.Response.Body,
            problem,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            },
            cancellationToken);
    };

    var rateLimitConfig = builder.Configuration
        .GetSection(RateLimitingOptions.SectionName)
        .Get<RateLimitingOptions>() ?? new RateLimitingOptions();

    static string GetClientIpPartitionKey(HttpContext httpContext)
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress;
        if (remoteIp == null)
        {
            return "unknown";
        }

        if (remoteIp.IsIPv4MappedToIPv6)
        {
            remoteIp = remoteIp.MapToIPv4();
        }

        return remoteIp.ToString();
    }

    // Login Policy: 5 req/min/IP
    rateLimiterOptions.AddPolicy(RateLimitPolicies.Login, httpContext =>
    {
        var clientIp = GetClientIpPartitionKey(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter(
            clientIp,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitConfig.Login.PermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitConfig.Login.WindowSeconds),
                QueueLimit = rateLimitConfig.Login.QueueLimit,
                AutoReplenishment = true
            });
    });

    // Registration Policy: 5 req/hr/IP
    rateLimiterOptions.AddPolicy(RateLimitPolicies.Registration, httpContext =>
    {
        var clientIp = GetClientIpPartitionKey(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter(
            clientIp,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitConfig.Registration.PermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitConfig.Registration.WindowSeconds),
                QueueLimit = rateLimitConfig.Registration.QueueLimit,
                AutoReplenishment = true
            });
    });

    // Booking Creation Policy: 10 req/min/IP
    rateLimiterOptions.AddPolicy(RateLimitPolicies.BookingCreation, httpContext =>
    {
        var clientIp = GetClientIpPartitionKey(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter(
            clientIp,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateLimitConfig.BookingCreation.PermitLimit,
                Window = TimeSpan.FromSeconds(rateLimitConfig.BookingCreation.WindowSeconds),
                QueueLimit = rateLimitConfig.BookingCreation.QueueLimit,
                AutoReplenishment = true
            });
    });
});

// Register Serilog
var loggerConfig = new LoggerConfiguration();
SerilogConfiguration.ConfigureLogger(loggerConfig, builder.Configuration, builder.Environment);
Log.Logger = loggerConfig.CreateLogger();
builder.Host.UseSerilog(Log.Logger, dispose: false);

// Register Problem Details
builder.Services.AddProblemDetails();

// Register Safe Logging
builder.Logging.AddSafeLogging();

// Configure Origin / Referer Validation (ADR-0003 §3)
builder.Services.Configure<OriginValidationOptions>(
    builder.Configuration.GetSection(OriginValidationOptions.SectionName));

// Configure CORS Policy (ADR-0001, ADR-0003)
var originValidationConfig = builder.Configuration
    .GetSection(OriginValidationOptions.SectionName)
    .Get<OriginValidationOptions>() ?? new OriginValidationOptions();
var allowedOrigins = (originValidationConfig.AllowedOrigins ?? new List<string>())
    .Where(o => !string.IsNullOrWhiteSpace(o))
    .Select(o => o.TrimEnd('/'))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

const string FrontendCorsPolicy = "FrontendOrigins";
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .WithExposedHeaders("ETag")
              .AllowCredentials();
    });
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .WithExposedHeaders("ETag")
              .AllowCredentials();
    });
});

// Configure Antiforgery / CSRF Protection (ADR-0003 §2, §5)
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = ".AspNetCore.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// Register Controllers with custom RFC 7807 validation problem details and camelCase options
builder.Services.AddControllersWithViews(options =>
{
    // Strict Origin/Referer matching against allowlist for unsafe methods (ADR-0003 §3)
    options.Filters.Add<OriginValidationFilter>();

    // Global CSRF synchronizer token validation on unsafe methods (ADR-0003 §2)
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
})
    .ConfigureApplicationPartManager(manager =>
    {
        manager.FeatureProviders.Add(
            new BookFlow.Api.Diagnostics.DevelopmentOnlyControllerFeatureProvider(builder.Environment.IsDevelopment()));
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problemDetails = new ValidationProblemDetails
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Title = "One or more validation errors occurred.",
                Status = StatusCodes.Status400BadRequest,
                Instance = context.HttpContext.Request.Path
            };

            foreach (var key in context.ModelState.Keys)
            {
                var entry = context.ModelState[key];
                if (entry != null && entry.Errors.Count > 0)
                {
                    var camelKey = CamelCasePathConverter.ToCamelCasePath(key);
                    var errors = entry.Errors.Select(e => e.ErrorMessage).ToArray();
                    problemDetails.Errors[camelKey] = errors;
                }
            }

            problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

            var result = new ObjectResult(problemDetails)
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
            result.ContentTypes.Add("application/problem+json");

            return result;
        };
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// Database Persistence Configuration (EF Core with SQL Server)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=DESKTOP-JUREQM4\\SQLEXPRESS;Database=BookFlowDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

builder.Services.AddDbContext<BookFlowDbContext>(options =>
{
    options.UseSqlServer(connectionString);
});

// ASP.NET Core Identity Configuration (AddIdentityCore with EF Core stores)
builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    // Password constraints
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequiredLength = 6;
    options.Password.RequiredUniqueChars = 1;

    // User constraints
    options.User.RequireUniqueEmail = true;
})
.AddRoles<IdentityRole>()
.AddRoleManager<RoleManager<IdentityRole>>()
.AddSignInManager<SignInManager<ApplicationUser>>()
.AddClaimsPrincipalFactory<ApplicationUserClaimsPrincipalFactory>()
.AddEntityFrameworkStores<BookFlowDbContext>();

// Authentication & Cookie Configuration (ADR-0002, ADR-0003)
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    // Periodic security-stamp validation interval per ADR-0002 (30-minute default)
    options.ValidationInterval = TimeSpan.FromMinutes(30);
});

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = IdentityConstants.ApplicationScheme;
    options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
    options.DefaultSignInScheme = IdentityConstants.ApplicationScheme;
})
.AddCookie(IdentityConstants.ApplicationScheme, options =>
{
    options.Cookie.Name = ".AspNetCore.Identity.Application";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;

    // Validate security stamp on principal validation events to invalidate revoked sessions
    options.Events.OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync;

    // Return 401 Unauthorized / 403 Forbidden instead of 302 Found redirects
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
})
.AddCookie(IdentityConstants.TwoFactorRememberMeScheme, options =>
{
    options.Cookie.Name = ".AspNetCore.Identity.TwoFactorRememberMe";
});

builder.Services.AddAuthorization();

// Application Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<BookFlow.Domain.Services.PhoneNormalizationService>();
builder.Services.AddScoped<BookFlow.Application.Interfaces.ICustomerMatchingStore, BookFlow.Infrastructure.Persistence.CustomerMatchingStore>();
builder.Services.AddScoped<BookFlow.Application.Services.CustomerMatchingService>();
builder.Services.AddScoped<IBusinessProfileService, BusinessProfileService>();
builder.Services.AddScoped<IServiceCatalogService, ServiceCatalogService>();
builder.Services.AddScoped<IPublicBookingService, PublicBookingService>();
builder.Services.AddScoped<IBookingCreationService, BookingCreationService>();
builder.Services.AddSingleton<IBookingReferenceGenerator, BookingReferenceGenerator>();
builder.Services.AddScoped<IAvailabilityCalculationService, AvailabilityCalculationService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IAvailabilityService, AvailabilityService>();
builder.Services.AddScoped<IAppointmentDirectory, AppointmentDirectory>();
builder.Services.AddScoped<IDashboardMetrics, DashboardMetrics>();
builder.Services.AddScoped<IAdminMetrics, AdminMetrics>();
builder.Services.AddScoped<IAdminBusinessDirectory, AdminBusinessDirectory>();
builder.Services.AddScoped<ICustomerDirectory, CustomerDirectory>();
builder.Services.AddScoped<ICustomerDetailsService, CustomerDetailsService>();
builder.Services.AddScoped<IAppointmentDetailsService, AppointmentDetailsService>();
builder.Services.AddScoped<IAppointmentReschedulingService, AppointmentReschedulingService>();
builder.Services.AddScoped<IAdminSeeder, AdminSeeder>();
builder.Services.AddHostedService<AdminStartupProvisioningHostedService>();

// Tenant Isolation Infrastructure (T-15)
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddScoped<TenantActionFilter>();

// Business Activation Enforcement (T-16)
builder.Services.AddScoped<BusinessActivationFilter>();

// OpenAPI / Swagger configuration for /api/v1/
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "BookFlow API",
        Version = "v1",
        Description = "BookFlow Modular Monolith REST API v1"
    });
});

var app = builder.Build();

// 1. Environment LogContext isolation (ensures concurrent test hosts never cross-contaminate environment labels)
app.Use(async (context, next) =>
{
    var hostEnv = context.RequestServices.GetService<IHostEnvironment>();
    var envName = hostEnv?.EnvironmentName ?? "Development";
    using (Serilog.Context.LogContext.PushProperty("Environment", envName))
    {
        await next();
    }
});

// 2. Forwarded Headers Middleware (must run before rate limiting and logging so client IP is securely extracted)
app.UseForwardedHeaders();

// 3. Serilog HTTP Request Logging Middleware (captures status codes, durations, trace IDs, endpoints; wraps exception handling)
app.UseSerilogRequestLogging(SerilogConfiguration.ConfigureRequestLogging);

// 4. Global Exception Handling Middleware (catches and maps downstream exceptions to ProblemDetails before Serilog completes request logging)
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 5. Safe Logging Middleware
app.UseMiddleware<SafeLoggingMiddleware>();

// 6. Request Payload Size Limit Middleware (enforces 1 MB limit for POST/PUT)
app.UseMiddleware<RequestPayloadSizeLimitMiddleware>();

// 7. HTTPS Redirection Middleware (enabled in non-development environments per ADR-0001 / ADR-0003)
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// 8. Endpoint Routing Middleware
app.UseRouting();

// 9. CORS Middleware (ADR-0001, ADR-0003)
app.UseCors(FrontendCorsPolicy);

// 10. Rate Limiter Middleware (enforces in-memory rate limiting per client IP)
app.UseRateLimiter();

// 6. Status Code Pages for standard RFC 7807 responses on non-exception error statuses
app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    if (httpContext.Response.HasStarted)
    {
        return;
    }

    var statusCode = httpContext.Response.StatusCode;
    httpContext.Response.ContentType = "application/problem+json";

    var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;

    var (type, title, detail) = statusCode switch
    {
        StatusCodes.Status400BadRequest => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            "Bad Request",
            "The request could not be processed due to invalid syntax or parameters."
        ),
        StatusCodes.Status401Unauthorized => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.2",
            "Unauthorized",
            "Authentication is required to access this resource."
        ),
        StatusCodes.Status404NotFound => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.5",
            "Not Found",
            "The requested resource was not found."
        ),
        StatusCodes.Status409Conflict => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Conflict",
            "A conflict occurred with the current state of the resource."
        ),
        StatusCodes.Status413PayloadTooLarge => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.14",
            "Payload Too Large",
            "The request payload exceeds the maximum allowed size of 1 MB."
        ),
        StatusCodes.Status429TooManyRequests => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.30",
            "Too Many Requests",
            "Too many requests. Please try again later."
        ),
        _ => (
            $"https://tools.ietf.org/html/rfc9110#section-15.{(statusCode >= 500 ? "6" : "5")}",
            ReasonPhrases.GetReasonPhrase(statusCode) ?? "Error",
            "An error occurred while processing your request."
        )
    };

    var problem = new ProblemDetails
    {
        Type = type,
        Title = title,
        Status = statusCode,
        Detail = detail,
        Instance = httpContext.Request.Path
    };
    problem.Extensions["traceId"] = traceId;

    await JsonSerializer.SerializeAsync(
        httpContext.Response.Body,
        problem,
        new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "BookFlow API v1");
        options.RoutePrefix = "swagger";
        options.HeadContent = "<script>fetch('/api/v1/auth/csrf', { method: 'GET', credentials: 'same-origin' });</script>";
        options.UseRequestInterceptor(
            "(request) => {" +
            "  var getCookie = function(name) {" +
            "    var cookies = document.cookie ? document.cookie.split(';') : [];" +
            "    for (var i = 0; i < cookies.length; i++) {" +
            "      var c = cookies[i].trim();" +
            "      if (c.indexOf(name + '=') === 0) {" +
            "        return decodeURIComponent(c.substring(name.length + 1));" +
            "      }" +
            "    }" +
            "    return null;" +
            "  };" +
            "  var method = (request.method || 'GET').toUpperCase();" +
            "  var isMutation = method === 'POST' || method === 'PUT' || method === 'PATCH' || method === 'DELETE';" +
            "  var isCsrfEndpoint = (request.url || '').indexOf('/api/v1/auth/csrf') !== -1;" +
            "  if (!isMutation || isCsrfEndpoint) {" +
            "    return request;" +
            "  }" +
            "  var token = getCookie('XSRF-TOKEN');" +
            "  if (token) {" +
            "    request.headers = request.headers || {};" +
            "    request.headers['X-XSRF-TOKEN'] = token;" +
            "    return request;" +
            "  }" +
            "  return fetch('/api/v1/auth/csrf', { method: 'GET', credentials: 'same-origin' })" +
            "    .then(function(response) {" +
            "      if (!response.ok) {" +
            "        throw new Error('CSRF bootstrap failed with HTTP ' + response.status);" +
            "      }" +
            "      var refreshedToken = getCookie('XSRF-TOKEN');" +
            "      if (!refreshedToken) {" +
            "        throw new Error('CSRF bootstrap succeeded but XSRF-TOKEN cookie was not found.');" +
            "      }" +
            "      request.headers = request.headers || {};" +
            "      request.headers['X-XSRF-TOKEN'] = refreshedToken;" +
            "      return request;" +
            "    });" +
            "}");
    });

    app.MapDiagnosticEndpoints();
}

app.UseAuthentication();
app.UseAuthorization();

// Business Activation Check Middleware (T-16)
app.UseBusinessActivation();

app.MapControllers();

try
{
    app.Run();
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
