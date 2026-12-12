using System.Security.Cryptography;
using BookFlow.Application.Interfaces;

namespace BookFlow.Infrastructure.Services;

public sealed class BookingReferenceGenerator : IBookingReferenceGenerator
{
    public string Generate() => RandomNumberGenerator.GetString("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 5);
}
