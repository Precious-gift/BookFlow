using BookFlow.Application.Exceptions;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

internal static class PublicBusinessQuery
{
    internal const string NotFoundMessage = "The requested business was not found.";

    internal static IQueryable<Business> ActiveBusiness(this BookFlowDbContext db, string slug)
    {
        if (slug.Length > BusinessProfileValidation.SlugMaxLength || !BusinessProfileValidation.HasValidSlugFormat(slug))
            throw new NotFoundException(NotFoundMessage);

        return db.Businesses.AsNoTracking().Where(b => b.Slug == slug && b.IsActive);
    }
}
