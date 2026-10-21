using BookFlow.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace BookFlow.Infrastructure.Identity;

public class ApplicationUser : IdentityUser
{
    public Business? Business { get; set; }
}
