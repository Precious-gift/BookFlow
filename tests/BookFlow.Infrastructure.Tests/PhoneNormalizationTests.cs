using BookFlow.Domain.Services;

namespace BookFlow.Infrastructure.Tests;

public class PhoneNormalizationTests
{
    private readonly PhoneNormalizationService normalizer = new();

    [Theory]
    [InlineData("+1 650-253-0000", null, "+16502530000")]
    [InlineData("+1 (650) 253 0000", null, "+16502530000")]
    [InlineData("020 7031 3000", "GB", "+442070313000")]
    [InlineData("0044 20 7031 3000", "GB", "+442070313000")]
    public void ValidNumbersUseE164(string input, string? region, string expected)
    {
        var result = normalizer.Normalize(input, region);
        Assert.True(result.IsValid);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void LocalWithoutRegionAndAlphanumericUseFallback()
    {
        Assert.False(normalizer.Normalize("020 7031 3000").IsValid);
        var result = normalizer.Normalize("ab-É 12");
        Assert.False(result.IsValid);
        Assert.Equal("ABÉ12", result.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("- ( )")]
    public void RejectsEmptyIdentities(string input) => Assert.Throws<ArgumentException>(() => normalizer.Normalize(input));

    [Fact]
    public void EnforcesFallbackLengthAndRejectsExtensions()
    {
        Assert.Equal(50, normalizer.Normalize(new string('a', 50)).Value.Length);
        Assert.Throws<ArgumentException>(() => normalizer.Normalize(new string('a', 51)));
        Assert.Throws<ArgumentException>(() => normalizer.Normalize("+1 650 253 0000 ext. 123"));
        Assert.Throws<ArgumentException>(() => normalizer.Normalize("+999 123 ext. 5"));
    }
}
