using BookFlow.Domain.Enums;

namespace BookFlow.Api.Tests.Unit;

public class AppointmentLifecycleTests
{
    public static IEnumerable<object[]> Matrix() =>
        from current in Enum.GetValues<AppointmentStatus>()
        from next in Enum.GetValues<AppointmentStatus>()
        select new object[] { current, next, current == next ||
            (current == AppointmentStatus.Pending && (next == AppointmentStatus.Confirmed || next == AppointmentStatus.Cancelled)) ||
            (current == AppointmentStatus.Confirmed && (next == AppointmentStatus.Completed || next == AppointmentStatus.Cancelled)) };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void LifecycleMatrix(AppointmentStatus current, AppointmentStatus next, bool allowed)
        => Assert.Equal(allowed, AppointmentLifecycle.CanTransition(current, next));

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 99)]
    [InlineData(99, 99)]
    public void UndefinedStatusesAreRejected(int current, int next)
        => Assert.False(AppointmentLifecycle.CanTransition((AppointmentStatus)current, (AppointmentStatus)next));
}
