using System.Text;
using System.Text.RegularExpressions;
using PhoneNumbers;

namespace BookFlow.Domain.Services;

public sealed record NormalizedPhone(string Value, bool IsValid);

public sealed class PhoneNormalizationService
{
    private static readonly PhoneNumberUtil PhoneUtil = PhoneNumberUtil.GetInstance();

    public NormalizedPhone Normalize(string input, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input)) throw new ArgumentException("Phone is required.", nameof(input));
        if (Regex.IsMatch(input, @"\d.*(?:\bext(?:ension)?\.?|[x#;])\s*[:=]?\s*\d+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new ArgumentException("Phone extensions are not supported.", nameof(input));

        try
        {
            var parsed = PhoneUtil.Parse(input, region?.ToUpperInvariant() ?? "ZZ");
            if (parsed.HasExtension) throw new ArgumentException("Phone extensions are not supported.", nameof(input));
            if (PhoneUtil.IsValidNumber(parsed))
                return new NormalizedPhone(PhoneUtil.Format(parsed, PhoneNumberFormat.E164), true);
        }
        catch (NumberParseException) { }

        var fallback = new StringBuilder();
        foreach (var rune in input.EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune)) fallback.Append(Rune.ToUpperInvariant(rune));
        if (fallback.Length is 0 or > 50) throw new ArgumentException("Phone identity must contain 1 to 50 characters.", nameof(input));
        return new NormalizedPhone(fallback.ToString(), false);
    }
}
