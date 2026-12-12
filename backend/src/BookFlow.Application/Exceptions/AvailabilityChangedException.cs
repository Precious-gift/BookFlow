namespace BookFlow.Application.Exceptions;

public sealed class AvailabilityChangedException(Exception inner)
    : Exception("The business has changed. Reload availability before saving again.", inner);
