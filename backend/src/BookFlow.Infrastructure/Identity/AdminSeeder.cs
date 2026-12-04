using System.ComponentModel.DataAnnotations;
using System.Data;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BookFlow.Infrastructure.Identity;

public class AdminSeeder : IAdminSeeder
{
    public const string LockResourceName = "BookFlow_Admin_Seed_Lock";
    public const int LockTimeoutMs = 30000;

    private readonly IConfiguration _configuration;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly BookFlowDbContext _dbContext;
    private readonly ILogger<AdminSeeder> _logger;

    public AdminSeeder(
        IConfiguration configuration,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        BookFlowDbContext dbContext,
        ILogger<AdminSeeder> logger)
    {
        _configuration = configuration;
        _userManager = userManager;
        _roleManager = roleManager;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var email = _configuration["AdminSeed:Email"]?.Trim();
        var password = _configuration["AdminSeed:Password"];

        var hasEmail = !string.IsNullOrWhiteSpace(email);
        var hasPassword = !string.IsNullOrWhiteSpace(password);

        // Ambiguity check: fail safely if partially configured
        if (hasEmail != hasPassword)
        {
            _logger.LogError("AdminSeed configuration is ambiguous. Both AdminSeed:Email and AdminSeed:Password must be provided.");
            throw new InvalidOperationException("AdminSeed configuration is ambiguous: both AdminSeed:Email and AdminSeed:Password must be provided.");
        }

        // If neither is provided, skip admin creation safely (do not create an insecure default account)
        if (!hasEmail && !hasPassword)
        {
            _logger.LogInformation("AdminSeed configuration not provided; skipping initial administrator provisioning.");
            return;
        }

        // Validate email format
        if (!new EmailAddressAttribute().IsValid(email!))
        {
            _logger.LogError("AdminSeed:Email '{Email}' is not a valid email address format.", email);
            throw new InvalidOperationException($"AdminSeed:Email '{email}' is not a valid email address.");
        }

        if (!await _dbContext.Database.CanConnectAsync(cancellationToken))
        {
            _logger.LogWarning("Database cannot be reached or does not exist. Skipping administrator startup provisioning.");
            return;
        }

        if (_dbContext.Database.IsSqlServer())
        {
            await SeedSqlServerAsync(email!, password!, cancellationToken);
        }
        else
        {
            await SeedFallbackAsync(email!, password!, cancellationToken);
        }
    }

    private async Task SeedSqlServerAsync(string email, string password, CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await AcquireSqlServerAppLockAsync(cancellationToken);

            await EnsureRolesExistAsync();

            if (await AdminUserAlreadyExistsAsync(cancellationToken))
            {
                _logger.LogInformation("Administrator account already exists. Skipping startup provisioning.");
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            await CreateAdminUserAsync(email, password);

            await transaction.CommitAsync(cancellationToken);
            _logger.LogInformation("Initial administrator successfully provisioned for email {Email}.", email);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to provision initial administrator account.");
            if (_dbContext.Database.CurrentTransaction != null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
    }

    private async Task AcquireSqlServerAppLockAsync(CancellationToken cancellationToken)
    {
        var connection = _dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "sp_getapplock";
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 60;

        var resourceParam = command.CreateParameter();
        resourceParam.ParameterName = "@Resource";
        resourceParam.Value = LockResourceName;
        command.Parameters.Add(resourceParam);

        var modeParam = command.CreateParameter();
        modeParam.ParameterName = "@LockMode";
        modeParam.Value = "Exclusive";
        command.Parameters.Add(modeParam);

        var ownerParam = command.CreateParameter();
        ownerParam.ParameterName = "@LockOwner";
        ownerParam.Value = "Transaction";
        command.Parameters.Add(ownerParam);

        var timeoutParam = command.CreateParameter();
        timeoutParam.ParameterName = "@LockTimeout";
        timeoutParam.Value = LockTimeoutMs;
        command.Parameters.Add(timeoutParam);

        var returnParam = command.CreateParameter();
        returnParam.ParameterName = "@ReturnValue";
        returnParam.Direction = ParameterDirection.ReturnValue;
        command.Parameters.Add(returnParam);

        await command.ExecuteNonQueryAsync(cancellationToken);

        var lockResult = Convert.ToInt32(returnParam.Value);
        if (lockResult < 0)
        {
            var message = lockResult switch
            {
                -1 => "Acquisition of startup application lock timed out.",
                -2 => "Acquisition of startup application lock was canceled.",
                -3 => "Deadlock occurred while acquiring startup application lock.",
                _ => $"Failed to acquire startup application lock (code: {lockResult})."
            };

            _logger.LogError("Failed to acquire SQL Server application lock: {Reason}", message);
            throw new InvalidOperationException(message);
        }

        _logger.LogInformation("SQL Server application lock acquired successfully (result code: {ResultCode}).", lockResult);
    }

    private static readonly SemaphoreSlim _fallbackSemaphore = new(1, 1);

    private async Task SeedFallbackAsync(string email, string password, CancellationToken cancellationToken)
    {
        await _fallbackSemaphore.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                await EnsureRolesExistAsync();

                if (await AdminUserAlreadyExistsAsync(cancellationToken))
                {
                    _logger.LogInformation("Administrator account already exists. Skipping startup provisioning.");
                    await transaction.CommitAsync(cancellationToken);
                    return;
                }

                await CreateAdminUserAsync(email, password);

                await transaction.CommitAsync(cancellationToken);
                _logger.LogInformation("Initial administrator successfully provisioned for email {Email}.", email);
            }
            catch
            {
                if (_dbContext.Database.CurrentTransaction != null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }
                throw;
            }
        }
        finally
        {
            _fallbackSemaphore.Release();
        }
    }

    private async Task EnsureRolesExistAsync()
    {
        if (!await _roleManager.RoleExistsAsync(AuthService.OwnerRole))
        {
            var ownerResult = await _roleManager.CreateAsync(new IdentityRole(AuthService.OwnerRole));
            if (!ownerResult.Succeeded && !await _roleManager.RoleExistsAsync(AuthService.OwnerRole))
            {
                throw new InvalidOperationException($"Failed to create system role '{AuthService.OwnerRole}'.");
            }
        }

        if (!await _roleManager.RoleExistsAsync(AuthService.AdminRole))
        {
            var adminResult = await _roleManager.CreateAsync(new IdentityRole(AuthService.AdminRole));
            if (!adminResult.Succeeded && !await _roleManager.RoleExistsAsync(AuthService.AdminRole))
            {
                throw new InvalidOperationException($"Failed to create system role '{AuthService.AdminRole}'.");
            }
        }
    }

    private async Task<bool> AdminUserAlreadyExistsAsync(CancellationToken cancellationToken)
    {
        var adminRole = await _roleManager.FindByNameAsync(AuthService.AdminRole);
        if (adminRole == null)
        {
            return false;
        }

        return await _dbContext.UserRoles.AnyAsync(ur => ur.RoleId == adminRole.Id, cancellationToken);
    }

    private async Task CreateAdminUserAsync(string email, string password)
    {
        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser != null)
        {
            _logger.LogError("A user with email {Email} already exists but does not hold the Admin role.", email);
            throw new InvalidOperationException($"A user with email '{email}' already exists but does not hold the Admin role.");
        }

        var adminUser = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };

        var createResult = await _userManager.CreateAsync(adminUser, password);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            _logger.LogError("Failed to create initial administrator: {Errors}", errors);
            throw new InvalidOperationException($"Failed to create initial administrator: {errors}");
        }

        var roleResult = await _userManager.AddToRoleAsync(adminUser, AuthService.AdminRole);
        if (!roleResult.Succeeded)
        {
            var errors = string.Join("; ", roleResult.Errors.Select(e => e.Description));
            _logger.LogError("Failed to assign Admin role: {Errors}", errors);
            throw new InvalidOperationException($"Failed to assign Admin role: {errors}");
        }
    }
}
