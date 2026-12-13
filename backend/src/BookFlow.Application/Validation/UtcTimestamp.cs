using System.Globalization;
using System.Text.RegularExpressions;

namespace BookFlow.Application.Validation;

public static class UtcTimestamp
{
    public static bool TryParse(string? value, out DateTime utc) =>
        DateTime.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc) &&
        Regex.IsMatch(value!, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?Z\z", RegexOptions.CultureInvariant);
}
