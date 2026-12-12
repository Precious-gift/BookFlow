using BookFlow.Application.Models.ServiceCatalog;
using BookFlow.Application.Validation;

namespace BookFlow.Infrastructure.Tests;

public class ServiceCatalogValidationTests
{
    [Fact]
    public void ValidRequest_IsAccepted_AndNameCanBeNormalized()
    {
        var request = ValidRequest();

        var errors = ServiceCatalogValidation.Validate(request);

        Assert.Empty(errors);
        Assert.Equal("Haircut", ServiceCatalogValidation.NormalizeName("  Haircut  "));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1441)]
    public void DurationOutsideInclusiveRange_IsRejected(int durationMinutes)
    {
        var request = ValidRequest();
        request.DurationMinutes = durationMinutes;

        var errors = ServiceCatalogValidation.Validate(request);

        Assert.Contains("durationMinutes", errors.Keys);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1440)]
    public void DurationBoundaries_AreAccepted(int durationMinutes)
    {
        var request = ValidRequest();
        request.DurationMinutes = durationMinutes;

        var errors = ServiceCatalogValidation.Validate(request);

        Assert.DoesNotContain("durationMinutes", errors.Keys);
    }

    [Fact]
    public void NameIsRequiredAndLimitedToConfiguredLength()
    {
        var request = ValidRequest();
        request.Name = "  ";
        Assert.Contains("name", ServiceCatalogValidation.Validate(request).Keys);

        request.Name = new string('x', ServiceCatalogValidation.NameMaxLength + 1);
        Assert.Contains("name", ServiceCatalogValidation.Validate(request).Keys);

        request.Name = new string('x', ServiceCatalogValidation.NameMaxLength);
        Assert.DoesNotContain("name", ServiceCatalogValidation.Validate(request).Keys);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(-10)]
    public void NegativePrice_IsRejected(decimal price)
    {
        var request = ValidRequest();
        request.Price = price;

        Assert.Contains("price", ServiceCatalogValidation.Validate(request).Keys);
    }

    [Fact]
    public void ZeroAndTwoDecimalPrices_AreAccepted_ButUnsupportedPrecisionIsRejected()
    {
        var zeroPrice = ValidRequest();
        zeroPrice.Price = 0m;
        Assert.DoesNotContain("price", ServiceCatalogValidation.Validate(zeroPrice).Keys);

        var precisePrice = ValidRequest();
        precisePrice.Price = 25.99m;
        Assert.DoesNotContain("price", ServiceCatalogValidation.Validate(precisePrice).Keys);

        var overPrecisionPrice = ValidRequest();
        overPrecisionPrice.Price = 25.999m;
        Assert.Contains("price", ServiceCatalogValidation.Validate(overPrecisionPrice).Keys);
    }

    [Fact]
    public void RequiredNumericAndBooleanPropertiesCannotBeOmitted()
    {
        var request = new CreateServiceRequest { Name = "Haircut" };

        var errors = ServiceCatalogValidation.Validate(request);

        Assert.Contains("durationMinutes", errors.Keys);
        Assert.Contains("price", errors.Keys);
        Assert.Contains("isActive", errors.Keys);
    }

    [Fact]
    public void IsActiveFalse_IsAcceptedAsSoftDeactivationState()
    {
        var request = ValidRequest();
        request.IsActive = false;

        Assert.DoesNotContain("isActive", ServiceCatalogValidation.Validate(request).Keys);
    }

    private static CreateServiceRequest ValidRequest() => new()
    {
        Name = "Haircut",
        DurationMinutes = 30,
        Price = 25m,
        IsActive = true
    };
}
