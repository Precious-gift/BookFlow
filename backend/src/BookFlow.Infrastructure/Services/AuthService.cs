using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ValidationException = BookFlow.Application.Exceptions.ValidationException;

namespace BookFlow.Infrastructure.Services;

public class AuthService : IAuthService
{
    public const string OwnerRole = "Owner";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly BookFlowDbContext _dbContext;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        BookFlowDbContext dbContext,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task RegisterOwnerAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        // 1. Validate inputs before executing database operations
        ValidateRegistrationRequest(request);

        var trimmedEmail = request.Email.Trim();
        var trimmedBusinessName = request.BusinessName.Trim();

        // 2. Pre-check for duplicate email to produce authoritative RFC 7807 400 Bad Request
        var existingUser = await _userManager.FindByEmailAsync(trimmedEmail);
        if (existingUser != null)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["email"] = new[] { "An account with this email address already exists." }
            });
        }

        // 3. Ensure the Owner role reliably exists
        await EnsureRoleExistsAsync(OwnerRole);

        // 4. Generate unique business slug respecting format ^[a-z0-9]+(-[a-z0-9]+)*$ and bounds
        var slug = await GenerateUniqueSlugAsync(trimmedBusinessName, cancellationToken);

        // 5. Execute atomic registration within a single relational database transaction
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Step 5a: Create Identity User
            var user = new ApplicationUser
            {
                UserName = trimmedEmail,
                Email = trimmedEmail
            };

            var userCreateResult = await _userManager.CreateAsync(user, request.Password);
            if (!userCreateResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();

                var errors = MapIdentityErrors(userCreateResult.Errors);
                throw new ValidationException(errors);
            }

            // Step 5b: Assign strictly the Owner role
            var roleAssignResult = await _userManager.AddToRoleAsync(user, OwnerRole);
            if (!roleAssignResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
                throw new InvalidOperationException("Failed to assign Owner role to the newly registered user.");
            }

            // Step 5c: Create 1:1 Business record with approved default attributes
            var business = new Business
            {
                Id = Guid.NewGuid(),
                OwnerId = user.Id,
                Name = trimmedBusinessName,
                Slug = slug,
                IsActive = true,
                TimeZoneId = "UTC",
                CurrencyCode = "USD",
                CurrencySymbol = "$"
            };

            await _dbContext.Businesses.AddAsync(business, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Step 5d: Commit the atomic transaction
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation("Successfully registered business owner for user {UserId} with business {BusinessId}", user.Id, business.Id);
        }
        catch
        {
            if (_dbContext.Database.CurrentTransaction != null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private static void ValidateRegistrationRequest(RegisterRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            AddError(errors, "email", "Email is required.");
        }
        else
        {
            var trimmedEmail = request.Email.Trim();
            if (trimmedEmail.Length > 256)
            {
                AddError(errors, "email", "Email must not exceed 256 characters.");
            }

            if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(trimmedEmail))
            {
                AddError(errors, "email", "Invalid email format.");
            }
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            AddError(errors, "password", "Password is required.");
        }

        if (string.IsNullOrWhiteSpace(request.BusinessName))
        {
            AddError(errors, "businessName", "Business name is required.");
        }
        else if (request.BusinessName.Trim().Length > 100)
        {
            AddError(errors, "businessName", "Business name must not exceed 100 characters.");
        }

        if (errors.Count > 0)
        {
            var dict = errors.ToDictionary(k => k.Key, v => v.Value.ToArray());
            throw new ValidationException(dict);
        }
    }

    private static void AddError(Dictionary<string, List<string>> errors, string key, string message)
    {
        if (!errors.TryGetValue(key, out var list))
        {
            list = new List<string>();
            errors[key] = list;
        }
        list.Add(message);
    }

    private async Task EnsureRoleExistsAsync(string roleName)
    {
        if (!await _roleManager.RoleExistsAsync(roleName))
        {
            try
            {
                var result = await _roleManager.CreateAsync(new IdentityRole(roleName));
                if (!result.Succeeded && !await _roleManager.RoleExistsAsync(roleName))
                {
                    throw new InvalidOperationException($"Could not ensure existence of role '{roleName}'.");
                }
            }
            catch (Exception)
            {
                if (!await _roleManager.RoleExistsAsync(roleName))
                {
                    throw;
                }
            }
        }
    }

    private async Task<string> GenerateUniqueSlugAsync(string businessName, CancellationToken cancellationToken)
    {
        var baseSlug = SlugGenerator.GenerateBaseSlug(businessName);
        var candidateSlug = baseSlug;
        var counter = 1;

        while (await _dbContext.Businesses.AnyAsync(b => b.Slug == candidateSlug, cancellationToken))
        {
            candidateSlug = SlugGenerator.FormatCollisionSlug(baseSlug, counter);
            counter++;
        }

        return candidateSlug;
    }

    private static Dictionary<string, string[]> MapIdentityErrors(IEnumerable<IdentityError> identityErrors)
    {
        var errors = new Dictionary<string, List<string>>();

        foreach (var error in identityErrors)
        {
            if (error.Code.Contains("Password", StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, "password", error.Description);
            }
            else if (error.Code.Contains("Email", StringComparison.OrdinalIgnoreCase) ||
                     error.Code.Contains("UserName", StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, "email", error.Description);
            }
            else
            {
                AddError(errors, "general", error.Description);
            }
        }

        return errors.ToDictionary(k => k.Key, v => v.Value.ToArray());
    }
}
