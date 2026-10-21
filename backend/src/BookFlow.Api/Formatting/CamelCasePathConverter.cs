using System.Text.Json;

namespace BookFlow.Api.Formatting;

public static class CamelCasePathConverter
{
    public static string ToCamelCasePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var trimmed = path.Trim();
        var prefix = string.Empty;

        if (trimmed.StartsWith("$."))
        {
            prefix = "$.";
            trimmed = trimmed[2..];
        }
        else if (trimmed.StartsWith('$'))
        {
            prefix = "$";
            trimmed = trimmed[1..];
        }

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return path;
        }

        var segments = trimmed.Split('.');
        var convertedSegments = segments.Select(ConvertSegment);

        return prefix + string.Join(".", convertedSegments);
    }

    private static string ConvertSegment(string segment)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return segment;
        }

        var bracketIndex = segment.IndexOf('[');
        if (bracketIndex > 0)
        {
            var propertyName = segment[..bracketIndex];
            var indexer = segment[bracketIndex..];
            return JsonNamingPolicy.CamelCase.ConvertName(propertyName) + indexer;
        }

        return JsonNamingPolicy.CamelCase.ConvertName(segment);
    }
}
