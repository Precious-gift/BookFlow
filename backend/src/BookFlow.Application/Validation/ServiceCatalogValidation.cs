using BookFlow.Application.Models.ServiceCatalog;

namespace BookFlow.Application.Validation;

public static class ServiceCatalogValidation
{
    public const int NameMaxLength = 100;
    public const int DurationMinimum = 5;
    public const int DurationMaximum = 1440;
    public const decimal PriceMaximum = 9999999999999999.99m;

    public static IDictionary<string, string[]> Validate(CreateServiceRequest? request)
    {
        return ValidateValues(
            request?.Name,
            request?.DurationMinutes,
            request?.Price,
            request?.IsActive);
    }

    public static IDictionary<string, string[]> Validate(UpdateServiceRequest? request)
    {
        return ValidateValues(
            request?.Name,
            request?.DurationMinutes,
            request?.Price,
            request?.IsActive);
    }

    public static string NormalizeName(string name) => name.Trim();

    private static IDictionary<string, string[]> ValidateValues(
        string? name,
        int? durationMinutes,
        decimal? price,
        bool? isActive)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(name))
        {
            AddError(errors, "name", "Name is required.");
        }
        else if (name.Trim().Length > NameMaxLength)
        {
            AddError(errors, "name", $"Name must not exceed {NameMaxLength} characters.");
        }

        if (!durationMinutes.HasValue)
        {
            AddError(errors, "durationMinutes", "Duration in minutes is required.");
        }
        else if (durationMinutes.Value < DurationMinimum || durationMinutes.Value > DurationMaximum)
        {
            AddError(errors, "durationMinutes", $"Duration must be between {DurationMinimum} and {DurationMaximum} minutes.");
        }

        if (!price.HasValue)
        {
            AddError(errors, "price", "Price is required.");
        }
        else if (price.Value < 0)
        {
            AddError(errors, "price", "Price must be greater than or equal to zero.");
        }
        else if (price.Value > PriceMaximum)
        {
            AddError(errors, "price", "Price exceeds the supported monetary range.");
        }
        else if (decimal.Round(price.Value, 2) != price.Value)
        {
            AddError(errors, "price", "Price must have no more than two decimal places.");
        }

        if (!isActive.HasValue)
        {
            AddError(errors, "isActive", "Active status is required.");
        }

        return errors.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void AddError(IDictionary<string, List<string>> errors, string key, string message)
    {
        if (!errors.TryGetValue(key, out var messages))
        {
            messages = new List<string>();
            errors[key] = messages;
        }

        messages.Add(message);
    }
}
