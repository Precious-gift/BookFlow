namespace BookFlow.Domain.Entities;

public class UnavailablePeriod
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }
    public string? Reason { get; set; }

    // Navigation property
    public Business Business { get; set; } = null!;
}
