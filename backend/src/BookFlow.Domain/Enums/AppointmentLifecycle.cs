namespace BookFlow.Domain.Enums;

public static class AppointmentLifecycle
{
    public static bool CanTransition(AppointmentStatus current, AppointmentStatus next) =>
        Enum.IsDefined(current) && Enum.IsDefined(next) &&
        (current == next || (current, next) is
            (AppointmentStatus.Pending, AppointmentStatus.Confirmed or AppointmentStatus.Cancelled) or
            (AppointmentStatus.Confirmed, AppointmentStatus.Completed or AppointmentStatus.Cancelled));
}
