using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class PublicBookingService(BookFlowDbContext db) : IPublicBookingService
{
    public async Task<PublicBusinessProfileResponse> GetProfileAsync(string slug, CancellationToken cancellationToken)
    {
        return await db.ActiveBusiness(slug)
            .Select(b => new PublicBusinessProfileResponse(b.Name, b.Slug, b.TimeZoneId,
                b.CurrencyCode, b.CurrencySymbol, b.Bio, b.LogoUrl))
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException(PublicBusinessQuery.NotFoundMessage);
    }

    public async Task<IReadOnlyList<PublicServiceResponse>> GetServicesAsync(string slug, CancellationToken cancellationToken)
    {
        var catalog = await db.ActiveBusiness(slug)
            .Select(b => new
            {
                Services = b.Services.Where(s => s.IsActive)
                    .OrderBy(s => s.Name).ThenBy(s => s.Id)
                    .Select(s => new PublicServiceResponse(s.Id, s.Name, s.DurationMinutes, s.Price))
                    .ToList()
            })
            .SingleOrDefaultAsync(cancellationToken);

        return catalog?.Services ?? throw new NotFoundException(PublicBusinessQuery.NotFoundMessage);
    }
}
