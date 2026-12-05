using BookFlow.Application.Models.BusinessProfile;

namespace BookFlow.Application.Interfaces;

public interface IBusinessProfileService
{
    Task<BusinessProfileResponse> GetAsync(Guid businessId, CancellationToken cancellationToken = default);

    Task<BusinessProfileResponse> UpdateAsync(
        Guid businessId,
        UpdateBusinessProfileRequest request,
        CancellationToken cancellationToken = default);
}
