using System.Security.Claims;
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
    public const string AdminRole = "Admin";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly BookFlowDbContext _dbContext;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        RoleManager<IdentityRole> roleManager,
        BookFlowDbContext dbContext,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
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
            _logger.LogWarning("Registration failed: Account with email {Email} already exists.", trimmedEmail);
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

    public async Task<bool> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ValidateLoginRequest(request);

        var trimmedEmail = request.Email.Trim();
        var user = await _userManager.FindByEmailAsync(trimmedEmail);
        if (user == null)
        {
            _logger.LogWarning("Authentication failed: User with email {Email} not found.", trimmedEmail);
            // Account-enumeration mitigation: do not reveal user existence
            throw new UnauthorizedException("Invalid email or password.");
        }

        var result = await _signInManager.PasswordSignInAsync(
            user.UserName ?? trimmedEmail,
            request.Password,
            isPersistent: true,
            lockoutOnFailure: false);

        if (!result.Succeeded)
        {
            _logger.LogWarning(
                "Authentication failed for user {UserId} (Email: {Email}). Reason: IsLockedOut={IsLockedOut}, IsNotAllowed={IsNotAllowed}, RequiresTwoFactor={RequiresTwoFactor}",
                user.Id, trimmedEmail, result.IsLockedOut, result.IsNotAllowed, result.RequiresTwoFactor);
            throw new UnauthorizedException("Invalid email or password.");
        }

        _logger.LogInformation("User {UserId} successfully signed in.", user.Id);
        return true;
    }

    public async Task LogoutAsync()
    {
        await _signInManager.SignOutAsync();
        _logger.LogInformation("Current user session signed out.");
    }

    public async Task<AuthMeResponse> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var userId = _userManager.GetUserId(principal);
        if (string.IsNullOrEmpty(userId))
        {
            throw new UnauthorizedException("User is not authenticated.");
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            throw new UnauthorizedException("Authenticated user account was not found.");
        }

        var roles = await _userManager.GetRolesAsync(user);

        string resolvedRole;
        Guid? businessId = null;

        if (roles.Contains(AdminRole))
        {
            resolvedRole = AdminRole;
            businessId = null;
        }
        else if (roles.Contains(OwnerRole))
        {
            resolvedRole = OwnerRole;

            var business = await _dbContext.Businesses
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.OwnerId == user.Id, cancellationToken);

            if (business == null)
            {
                // ADR-0004 §4: Orphaned principal returns 404 Not Found
                throw new NotFoundException("Business associated with this owner account was not found.");
            }

            businessId = business.Id;
        }
        else
        {
            throw new UnauthorizedException("User has no authorized role.");
        }

        return new AuthMeResponse
        {
            Id = user.Id,
            Email = user.Email ?? string.Empty,
            Role = resolvedRole,
            BusinessId = businessId
        };
    }

    public async Task ChangePasswordAsync(ClaimsPrincipal principal, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        ValidateChangePasswordRequest(request);

        var userId = _userManager.GetUserId(principal);
        if (string.IsNullOrEmpty(userId))
        {
            throw new UnauthorizedException("User is not authenticated.");
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            throw new UnauthorizedException("Authenticated user account was not found.");
        }

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password change failed for user {UserId}: current password was incorrect or new password did not meet complexity requirements.", user.Id);
            var errors = new Dictionary<string, List<string>>();

            foreach (var error in result.Errors)
            {
                if (error.Code.Contains("PasswordMismatch", StringComparison.OrdinalIgnoreCase))
                {
                    AddError(errors, "currentPassword", "Current password is incorrect.");
                }
                else
                {
                    AddError(errors, "newPassword", error.Description);
                }
            }

            throw new ValidationException(errors.ToDictionary(k => k.Key, v => v.Value.ToArray()));
        }

        // T-09: Update security stamp upon password change
        await _userManager.UpdateSecurityStampAsync(user);

        _logger.LogInformation("Password successfully updated for user {UserId}.", user.Id);
    }

    private static void ValidateLoginRequest(LoginRequest request)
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

        if (errors.Count > 0)
        {
            var dict = errors.ToDictionary(k => k.Key, v => v.Value.ToArray());
            throw new ValidationException(dict);
        }
    }

    private static void ValidateChangePasswordRequest(ChangePasswordRequest request)
    {
        var errors = new Dictionary<string, List<string>>();

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            AddError(errors, "currentPassword", "Current password is required.");
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword))
        {
            AddError(errors, "newPassword", "New password is required.");
        }
        else if (request.NewPassword.Length < 6)
        {
            AddError(errors, "newPassword", "New password must be at least 6 characters.");
        }

        if (!string.IsNullOrEmpty(request.ConfirmPassword) && request.NewPassword != request.ConfirmPassword)
        {
            AddError(errors, "confirmPassword", "New password and confirmation password do not match.");
        }

        if (errors.Count > 0)
        {
            var dict = errors.ToDictionary(k => k.Key, v => v.Value.ToArray());
            throw new ValidationException(dict);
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
