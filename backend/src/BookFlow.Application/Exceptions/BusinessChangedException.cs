namespace BookFlow.Application.Exceptions;

public sealed class BusinessChangedException(Exception? inner = null)
    : Exception("The business has changed. Reload its details before saving again.", inner);
