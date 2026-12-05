using BookFlow.Application.Models.BusinessProfile;
using BookFlow.Application.Validation;

namespace BookFlow.Infrastructure.Tests;

public class BusinessProfileValidationTests
{
    [Fact]
    public void ValidProfile_IsAccepted()
    {
        var errors = BusinessProfileValidation.Validate(ValidRequest());

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("Uppercase")]
    [InlineData("contains space")]
    [InlineData("valid-slug ")]
    [InlineData("leading-")]
    [InlineData("-trailing")]
    [InlineData("double--hyphen")]
    public void InvalidSlugCharactersOrFormat_AreRejected(string slug)
    {
        var request = ValidRequest();
        request.Slug = slug;
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("slug"));
    }

    [Fact]
    public void SlugMaximumLength_IsEnforced()
    {
        var request = ValidRequest();
        request.Slug = new string('a', BusinessProfileValidation.SlugMaxLength + 1);
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("slug"));
    }

    [Fact]
    public void NameMaximumLength_IsEnforced()
    {
        var request = ValidRequest();
        request.Name = new string('a', BusinessProfileValidation.NameMaxLength + 1);
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("name"));
    }

    [Fact]
    public void BioMaximumLength_IsEnforced()
    {
        var request = ValidRequest();
        request.Bio = new string('a', BusinessProfileValidation.BioMaxLength + 1);
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("bio"));
    }

    [Theory]
    [InlineData("Africa/Lagos")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Tokyo")]
    [InlineData("UTC")]
    public void ValidIanaTimeZone_IsAccepted(string timeZoneId)
    {
        var request = ValidRequest();
        request.TimeZoneId = timeZoneId;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.False(errors.ContainsKey("timeZoneId"));
    }

    [Theory]
    [InlineData("Not/ARealZone")]
    [InlineData("Eastern Standard Time")]
    [InlineData("")]
    public void InvalidOrWindowsTimeZone_IsRejected(string timeZoneId)
    {
        var request = ValidRequest();
        request.TimeZoneId = timeZoneId;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("timeZoneId"));
    }

    [Theory]
    [InlineData("https://example.com/logo.png")]
    [InlineData("http://localhost/logo.svg")]
    public void AbsoluteHttpLogoUrl_IsAccepted(string logoUrl)
    {
        var request = ValidRequest();
        request.LogoUrl = logoUrl;
        var errors = BusinessProfileValidation.Validate(request);

        Assert.False(errors.ContainsKey("logoUrl"));
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("ftp://example.com/logo.png")]
    public void InvalidLogoUrl_IsRejected(string logoUrl)
    {
        var request = ValidRequest();
        request.LogoUrl = logoUrl;
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("logoUrl"));
    }

    [Fact]
    public void LogoUrlMaximumLength_IsEnforced()
    {
        var request = ValidRequest();
        request.LogoUrl = "https://example.com/" + new string('a', BusinessProfileValidation.LogoUrlMaxLength);
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("logoUrl"));
    }

    [Fact]
    public void CurrencyFields_AreValidatedAsARequiredPair()
    {
        var request = ValidRequest();
        request.CurrencyCode = null;
        request.CurrencySymbol = null;
        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("currencyCode"));
        Assert.True(errors.ContainsKey("currencySymbol"));
    }

    [Fact]
    public void ValidBusinessContactInformation_IsAccepted()
    {
        var request = ValidRequest();
        request.Category = "Barbershop";
        request.Address = "14 Admiralty Way, Lekki Phase 1, Lagos, Nigeria";
        request.Phone = "+234 801 234 5678";
        request.Email = "contact@example.com";

        var errors = BusinessProfileValidation.Validate(request);

        Assert.Empty(errors);
    }

    [Fact]
    public void OptionalBusinessContactInformation_AllowsNullAndWhitespaceValues()
    {
        var request = ValidRequest();
        request.Category = "  ";
        request.Address = null;
        request.Phone = string.Empty;
        request.Email = "   ";

        var errors = BusinessProfileValidation.Validate(request);

        Assert.Empty(errors);
        Assert.Null(BusinessProfileValidation.NormalizeOptional(request.Category));
        Assert.Null(BusinessProfileValidation.NormalizeOptional(request.Phone));
    }

    [Theory]
    [InlineData("category", 101)]
    [InlineData("address", 501)]
    [InlineData("phone", 33)]
    [InlineData("email", 257)]
    public void BusinessContactInformation_MaximumLengths_AreEnforced(string field, int length)
    {
        var request = ValidRequest();
        var value = field == "email"
            ? $"{new string('a', length - 12)}@example.com"
            : new string('a', length);

        switch (field)
        {
            case "category": request.Category = value; break;
            case "address": request.Address = value; break;
            case "phone": request.Phone = "+" + new string('1', length - 1); break;
            case "email": request.Email = value; break;
        }

        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey(field));
    }

    [Theory]
    [InlineData("+234 801 234 5678")]
    [InlineData("+1 (555) 234-8901")]
    [InlineData("001-44-20-1234-5678")]
    public void InternationalPhoneFormats_AreAccepted(string phone)
    {
        var request = ValidRequest();
        request.Phone = phone;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.False(errors.ContainsKey("phone"));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("+abc 123456")]
    [InlineData("+234 801 234 5678 ext 9")]
    public void ClearlyInvalidPhoneFormats_AreRejected(string phone)
    {
        var request = ValidRequest();
        request.Phone = phone;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("phone"));
    }

    [Theory]
    [InlineData("contact@example.com")]
    [InlineData("hello+bookflow@example.co.uk")]
    public void ValidBusinessEmails_AreAccepted(string email)
    {
        var request = ValidRequest();
        request.Email = email;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.False(errors.ContainsKey("email"));
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("contact@example")]
    public void InvalidBusinessEmails_AreRejected(string email)
    {
        var request = ValidRequest();
        request.Email = email;

        var errors = BusinessProfileValidation.Validate(request);

        Assert.True(errors.ContainsKey("email"));
    }

    [Fact]
    public void RequestPresenceTracking_DistinguishesOmittedAndExplicitNullFields()
    {
        var omitted = ValidRequest();
        var explicitlyCleared = ValidRequest();
        explicitlyCleared.Category = null;
        explicitlyCleared.Email = null;

        Assert.False(omitted.IsCategorySpecified);
        Assert.False(omitted.IsEmailSpecified);
        Assert.True(explicitlyCleared.IsCategorySpecified);
        Assert.True(explicitlyCleared.IsEmailSpecified);
    }

    private static UpdateBusinessProfileRequest ValidRequest() => new()
    {
        Name = "Acme Services",
        Slug = "acme-services",
        TimeZoneId = "Africa/Lagos",
        CurrencyCode = "USD",
        CurrencySymbol = "$",
        Bio = "Professional services",
        LogoUrl = null
    };
}
