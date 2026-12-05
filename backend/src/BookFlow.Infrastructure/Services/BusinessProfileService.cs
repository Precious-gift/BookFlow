using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.BusinessProfile;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class BusinessProfileService : IBusinessProfileService
{
    private readonly BookFlowDbContext _dbContext;

    public BusinessProfileService(BookFlowDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<BusinessProfileResponse> GetAsync(Guid businessId, CancellationToken cancellationToken = default)
    {
        var business = await _dbContext.Businesses
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);

        return business == null
            ? throw new NotFoundException("The business associated with this owner account was not found.")
            : ToResponse(business);
    }

    public async Task<BusinessProfileResponse> UpdateAsync(
        Guid businessId,
        UpdateBusinessProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationErrors = BusinessProfileValidation.Validate(request);
        if (validationErrors.Count > 0)
        {
            throw new ValidationException(validationErrors);
        }

        var business = await _dbContext.Businesses
            .SingleOrDefaultAsync(b => b.Id == businessId, cancellationToken);

        if (business == null)
        {
            throw new NotFoundException("The business associated with this owner account was not found.");
        }

        var name = BusinessProfileValidation.NormalizeRequired(request.Name!);
        var slug = BusinessProfileValidation.NormalizeRequired(request.Slug!);
        var timeZoneId = BusinessProfileValidation.NormalizeRequired(request.TimeZoneId!);
        var currencyCode = BusinessProfileValidation.NormalizeRequired(request.CurrencyCode!);
        var currencySymbol = BusinessProfileValidation.NormalizeRequired(request.CurrencySymbol!);
        var bio = BusinessProfileValidation.NormalizeOptional(request.Bio);
        var logoUrl = BusinessProfileValidation.NormalizeOptional(request.LogoUrl);

        var slugInUse = await _dbContext.Businesses
            .AsNoTracking()
            .AnyAsync(b => b.Slug == slug && b.Id != business.Id, cancellationToken);

        if (slugInUse)
        {
            throw new ConflictException("The requested slug is already in use.");
        }

        // Apply only the supported profile fields to the tracked tenant entity.
        // CurrencyCode and CurrencySymbol are assigned in the same SaveChanges unit.
        business.Name = name;
        business.Slug = slug;
        business.TimeZoneId = timeZoneId;
        business.CurrencyCode = currencyCode;
        business.CurrencySymbol = currencySymbol;
        business.Bio = bio;
        business.LogoUrl = logoUrl;

        if (request.IsCategorySpecified)
        {
            business.Category = BusinessProfileValidation.NormalizeOptional(request.Category);
        }

        if (request.IsAddressSpecified)
        {
            business.Address = BusinessProfileValidation.NormalizeOptional(request.Address);
        }

        if (request.IsPhoneSpecified)
        {
            business.Phone = BusinessProfileValidation.NormalizeOptional(request.Phone);
        }

        if (request.IsEmailSpecified)
        {
            business.Email = BusinessProfileValidation.NormalizeOptional(request.Email);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The business profile was modified by another request. Please retry.");
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new ConflictException("The requested slug is already in use.");
        }

        return ToResponse(business);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.GetBaseException() is SqlException sqlException &&
               (sqlException.Number == 2601 || sqlException.Number == 2627);
    }

    private static BusinessProfileResponse ToResponse(Business business) => new()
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
