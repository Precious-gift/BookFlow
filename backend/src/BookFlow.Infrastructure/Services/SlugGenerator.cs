using System.Text.RegularExpressions;

namespace BookFlow.Infrastructure.Services;

public static class SlugGenerator
{
    private static readonly Regex MultipleHyphensRegex = new("-{2,}", RegexOptions.Compiled);
    private static readonly Regex InvalidCharsRegex = new("[^a-z0-9-]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"[\s_]+", RegexOptions.Compiled);

    public const string FallbackSlug = "business";
    public const int MaxSlugLength = 100;
    public const int MaxBaseSlugLength = 80;

    /// <summary>
    /// Generates a valid slug according to ^[a-z0-9]+(-[a-z0-9]+)*$ and max length bounds.
    /// </summary>
    public static string GenerateBaseSlug(string businessName)
    {
        if (string.IsNullOrWhiteSpace(businessName))
        {
            return FallbackSlug;
        }

        var normalized = businessName.Trim().ToLowerInvariant();

        // Convert spaces and underscores to hyphens
        normalized = WhitespaceRegex.Replace(normalized, "-");

        // Strip non-alphanumeric, non-hyphen characters
        normalized = InvalidCharsRegex.Replace(normalized, string.Empty);

        // Collapse multiple consecutive hyphens into a single hyphen
        normalized = MultipleHyphensRegex.Replace(normalized, "-");

        // Trim leading and trailing hyphens
        normalized = normalized.Trim('-');

        if (string.IsNullOrWhiteSpace(normalized))
        {
            return FallbackSlug;
        }

        // Ensure base slug leaves room for collision suffixes without exceeding 100 chars
        if (normalized.Length > MaxBaseSlugLength)
        {
            normalized = normalized[..MaxBaseSlugLength].TrimEnd('-');
            if (string.IsNullOrWhiteSpace(normalized))
            {
                normalized = FallbackSlug;
            }
        }

        return normalized;
    }

    /// <summary>
    /// Appends a collision counter ensuring format ^[a-z0-9]+(-[a-z0-9]+)*$ and length &lt;= 100.
    /// </summary>
    public static string FormatCollisionSlug(string baseSlug, int counter)
    {
        var suffix = $"-{counter}";
        var allowedBaseLength = MaxSlugLength - suffix.Length;
        var trimmedBase = baseSlug.Length > allowedBaseLength
            ? baseSlug[..allowedBaseLength].TrimEnd('-')
            : baseSlug;

        if (string.IsNullOrWhiteSpace(trimmedBase))
        {
            trimmedBase = FallbackSlug;
        }

        return $"{trimmedBase}{suffix}";
    }
}
