using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using BookFlow.Application.Models.BusinessProfile;

namespace BookFlow.Application.Validation;

public static partial class BusinessProfileValidation
{
    public const int NameMaxLength = 100;
    public const int SlugMaxLength = 100;
    public const int CurrencyCodeMaxLength = 10;
    public const int CurrencySymbolMaxLength = 5;
    public const int BioMaxLength = 2000;
    public const int LogoUrlMaxLength = 2048;
    public const int CategoryMaxLength = 100;
    public const int AddressMaxLength = 500;
    public const int PhoneMaxLength = 32;
    public const int EmailMaxLength = 256;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public static bool HasValidSlugFormat(string slug) => SlugRegex().IsMatch(slug);

    [GeneratedRegex("^\\+?[0-9][0-9\\s().-]*[0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex BusinessEmailRegex();

    public static IDictionary<string, string[]> Validate(UpdateBusinessProfileRequest? request)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (request == null)
        {
            AddError(errors, "request", "Request body is required.");
            return ToErrorDictionary(errors);
        }

        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            AddError(errors, "name", "Name is required.");
        }
        else if (name.Length > NameMaxLength)
        {
            AddError(errors, "name", $"Name must not exceed {NameMaxLength} characters.");
        }

        var slug = request.Slug;
        if (string.IsNullOrWhiteSpace(slug))
        {
            AddError(errors, "slug", "Slug is required.");
        }
        else
        {
            if (slug.Length > SlugMaxLength)
            {
                AddError(errors, "slug", $"Slug must not exceed {SlugMaxLength} characters.");
            }

            if (!HasValidSlugFormat(slug))
            {
                AddError(errors, "slug", "Slug must contain only lowercase letters, digits, and single hyphens between segments.");
            }
        }

        var timeZoneId = request.TimeZoneId?.Trim();
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            AddError(errors, "timeZoneId", "Time zone is required.");
        }
        else if (!IanaTimeZoneValidator.IsValid(timeZoneId))
        {
            AddError(errors, "timeZoneId", "Time zone must be a valid IANA time zone identifier.");
        }

        var currencyCode = request.CurrencyCode?.Trim();
        var currencySymbol = request.CurrencySymbol?.Trim();
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            AddError(errors, "currencyCode", "Currency code is required.");
        }
        else if (currencyCode.Length > CurrencyCodeMaxLength)
        {
            AddError(errors, "currencyCode", $"Currency code must not exceed {CurrencyCodeMaxLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(currencySymbol))
        {
            AddError(errors, "currencySymbol", "Currency symbol is required.");
        }
        else if (currencySymbol.Length > CurrencySymbolMaxLength)
        {
            AddError(errors, "currencySymbol", $"Currency symbol must not exceed {CurrencySymbolMaxLength} characters.");
        }

        if (request.Bio is { Length: > BioMaxLength })
        {
            AddError(errors, "bio", $"Bio must not exceed {BioMaxLength} characters.");
        }

        var logoUrl = request.LogoUrl?.Trim();
        if (!string.IsNullOrWhiteSpace(logoUrl))
        {
            if (logoUrl.Length > LogoUrlMaxLength)
            {
                AddError(errors, "logoUrl", $"Logo URL must not exceed {LogoUrlMaxLength} characters.");
            }
            else if (!Uri.TryCreate(logoUrl, UriKind.Absolute, out var uri) ||
                     (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                AddError(errors, "logoUrl", "Logo URL must be an absolute HTTP or HTTPS URL.");
            }
        }

        ValidateOptionalText(errors, "category", request.Category, request.IsCategorySpecified, CategoryMaxLength);
        ValidateOptionalText(errors, "address", request.Address, request.IsAddressSpecified, AddressMaxLength);
        ValidatePhone(errors, request.Phone, request.IsPhoneSpecified);
        ValidateEmail(errors, request.Email, request.IsEmailSpecified);

        return ToErrorDictionary(errors);
    }

    public static string NormalizeRequired(string value) => value.Trim();

    public static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static void ValidateOptionalText(
        Dictionary<string, List<string>> errors,
        string key,
        string? value,
        bool isSpecified,
        int maxLength)
    {
        if (!isSpecified)
        {
            return;
        }

        var normalized = NormalizeOptional(value);
        if (normalized is not null && normalized.Length > maxLength)
        {
            AddError(errors, key, $"{key switch
            {
                "category" => "Category",
                "address" => "Address",
                _ => key
            }} must not exceed {maxLength} characters.");
        }
    }

    private static void ValidatePhone(Dictionary<string, List<string>> errors, string? value, bool isSpecified)
    {
        if (!isSpecified)
        {
            return;
        }

        var normalized = NormalizeOptional(value);
        if (normalized is null)
        {
            return;
        }

        var digitCount = normalized.Count(char.IsDigit);
        if (normalized.Length > PhoneMaxLength ||
            digitCount is < 7 or > 15 ||
            !PhoneRegex().IsMatch(normalized))
        {
            AddError(errors, "phone", "Phone must be a valid international telephone number.");
        }
    }

    private static void ValidateEmail(Dictionary<string, List<string>> errors, string? value, bool isSpecified)
    {
        if (!isSpecified)
        {
            return;
        }

        var normalized = NormalizeOptional(value);
        if (normalized is not null &&
            (normalized.Length > EmailMaxLength ||
             !new EmailAddressAttribute().IsValid(normalized) ||
             !BusinessEmailRegex().IsMatch(normalized)))
        {
            AddError(errors, "email", "Email must be a valid business contact email address.");
        }
    }

    private static void AddError(Dictionary<string, List<string>> errors, string key, string message)
    {
        if (!errors.TryGetValue(key, out var messages))
        {
            messages = new List<string>();
            errors[key] = messages;
        }

        messages.Add(message);
    }

    private static IDictionary<string, string[]> ToErrorDictionary(Dictionary<string, List<string>> errors) =>
        errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
}

public static class IanaTimeZoneValidator
{
    public static bool IsValid(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId) ||
            timeZoneId.Contains('\0'))
        {
            return false;
        }

        try
        {
            // On Windows, this conversion API distinguishes IANA identifiers from
            // Windows-only identifiers while remaining available in the .NET 8 runtime.
            if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out _))
            {
                return false;
            }

            _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
