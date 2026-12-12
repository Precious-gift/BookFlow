namespace BookFlow.Domain.Entities;

public class WorkingPeriod
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public bool EndsAtMidnight { get; set; } = false;

    /// <summary>Exclusive end in ticks from the start of the associated local weekday.</summary>
    public long GetEffectiveEndTicks() => EndsAtMidnight ? TimeSpan.TicksPerDay : EndTime.Ticks;

    // Navigation property
    public Business Business { get; set; } = null!;
}
