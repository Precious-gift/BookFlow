namespace BookFlow.Application.Models.Auth;

public class AuthMeResponse
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public Guid? BusinessId { get; set; }
}
