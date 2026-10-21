using BookFlow.Application.Models.Auth;

namespace BookFlow.Application.Interfaces;

public interface IAuthService
{
    Task RegisterOwnerAsync(RegisterRequest request, CancellationToken cancellationToken = default);
}
