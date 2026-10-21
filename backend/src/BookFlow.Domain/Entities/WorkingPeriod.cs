namespace BookFlow.Domain.Entities;

public class WorkingPeriod
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    // Navigation property
    public Business Business { get; set; } = null!;
}
