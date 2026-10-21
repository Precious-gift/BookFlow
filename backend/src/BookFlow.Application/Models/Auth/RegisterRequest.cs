using System.ComponentModel.DataAnnotations;

namespace BookFlow.Application.Models.Auth;

public class RegisterRequest
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    [StringLength(256, ErrorMessage = "Email must not exceed 256 characters.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Business name is required.")]
    [StringLength(100, ErrorMessage = "Business name must not exceed 100 characters.")]
    public string BusinessName { get; set; } = string.Empty;
}
