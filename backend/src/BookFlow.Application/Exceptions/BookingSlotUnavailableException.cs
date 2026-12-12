namespace BookFlow.Application.Exceptions;

public sealed class BookingSlotUnavailableException() : ConflictException(
    "The requested time slot is no longer available. Please select another time.");
