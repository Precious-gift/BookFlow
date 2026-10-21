namespace BookFlow.Domain.Entities;

public class Customer
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedPhone { get; set; } = string.Empty;
    public bool IsPhoneValid { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }

    // Navigation properties
    public Business Business { get; set; } = null!;
    public ICollection<Appointment> Appointments { get; set; } = new List<Appointment>();
}
