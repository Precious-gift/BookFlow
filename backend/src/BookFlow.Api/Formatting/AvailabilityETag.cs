namespace BookFlow.Api.Formatting;

public static class AvailabilityETag
{
    public static string Format(byte[] version)
    {
        if (version.Length != 8)
            throw new ArgumentException("Expected an eight-byte SQL Server rowversion.", nameof(version));

        return $"\"0x{Convert.ToHexString(version)}\"";
    }

    public static byte[]? Parse(string? value)
    {
        if (value is not { Length: 20 } || !value.StartsWith("\"0x", StringComparison.Ordinal) || value[^1] != '"')
            return null;

        var digits = value.AsSpan(3, 16);
        foreach (var digit in digits)
        {
            if (!char.IsAsciiHexDigitUpper(digit))
                return null;
        }
        return Convert.FromHexString(digits);
    }
}
