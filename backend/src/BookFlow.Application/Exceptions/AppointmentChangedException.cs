namespace BookFlow.Application.Exceptions;

public sealed class AppointmentChangedException(Exception? inner = null)
    : Exception("The appointment has changed. Reload its details before saving again.", inner);
