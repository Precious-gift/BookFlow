using System.Security.Claims;
using BookFlow.Application.Models.Auth;

namespace BookFlow.Application.Interfaces;

public interface IAuthService
{
    Task RegisterOwnerAsync(RegisterRequest request, CancellationToken cancellationToken = default);
    Task<bool> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync();
    Task<AuthMeResponse> GetCurrentUserAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task ChangePasswordAsync(ClaimsPrincipal principal, ChangePasswordRequest request, CancellationToken cancellationToken = default);
}
