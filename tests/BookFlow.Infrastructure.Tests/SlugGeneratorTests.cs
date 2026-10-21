using System.Text.RegularExpressions;
using BookFlow.Infrastructure.Services;
using Xunit;

namespace BookFlow.Infrastructure.Tests;

public class SlugGeneratorTests
{
    private static readonly Regex SlugRegex = new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.Compiled);

    [Theory]
    [InlineData("Acme Hair Studio", "acme-hair-studio")]
    [InlineData("Dr. John's Clinic & Spa!", "dr-johns-clinic-spa")]
    [InlineData("   Leading and Trailing Spaces   ", "leading-and-trailing-spaces")]
    [InlineData("Multiple---Hyphens___and   spaces", "multiple-hyphens-and-spaces")]
    [InlineData("123 Barber Shop 456", "123-barber-shop-456")]
    [InlineData("Special#@$%Characters!*", "specialcharacters")]
    public void GenerateBaseSlug_ProducesExpectedSlug(string input, string expected)
    {
        var slug = SlugGenerator.GenerateBaseSlug(input);

        Assert.Equal(expected, slug);
        Assert.Matches(SlugRegex, slug);
        Assert.True(slug.Length <= SlugGenerator.MaxBaseSlugLength);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!@#$%^&*()_+")]
    [InlineData("---")]
    public void GenerateBaseSlug_EmptyOrInvalidInput_ReturnsFallbackSlug(string input)
    {
        var slug = SlugGenerator.GenerateBaseSlug(input);

        Assert.Equal(SlugGenerator.FallbackSlug, slug);
        Assert.Matches(SlugRegex, slug);
    }

    [Fact]
    public void GenerateBaseSlug_ExceedingMaxBaseLength_TruncatesCleanly()
    {
        var veryLongName = new string('a', 150);
        var slug = SlugGenerator.GenerateBaseSlug(veryLongName);

        Assert.Equal(SlugGenerator.MaxBaseSlugLength, slug.Length);
        Assert.Matches(SlugRegex, slug);
        Assert.False(slug.EndsWith('-'));
    }

    [Fact]
    public void GenerateBaseSlug_ExceedingMaxBaseLengthWithTrailingHyphenAfterTruncation_TrimsTrailingHyphen()
    {
        // 79 'a's, followed by a space (which becomes hyphen), followed by more characters
        var nameWithHyphenAtBoundary = new string('a', 79) + " " + new string('b', 50);
        var slug = SlugGenerator.GenerateBaseSlug(nameWithHyphenAtBoundary);

        Assert.True(slug.Length <= SlugGenerator.MaxBaseSlugLength);
        Assert.False(slug.EndsWith('-'));
        Assert.Matches(SlugRegex, slug);
    }

    [Theory]
    [InlineData("acme-hair-studio", 1, "acme-hair-studio-1")]
    [InlineData("acme-hair-studio", 2, "acme-hair-studio-2")]
    [InlineData("acme-hair-studio", 42, "acme-hair-studio-42")]
    public void FormatCollisionSlug_AppendsCounterCorrectly(string baseSlug, int counter, string expected)
    {
        var collisionSlug = SlugGenerator.FormatCollisionSlug(baseSlug, counter);

        Assert.Equal(expected, collisionSlug);
        Assert.Matches(SlugRegex, collisionSlug);
        Assert.True(collisionSlug.Length <= SlugGenerator.MaxSlugLength);
    }

    [Fact]
    public void FormatCollisionSlug_WhenCombinedLengthExceedsMax_TruncatesBaseToFitWithin100Chars()
    {
        var longBaseSlug = new string('a', 98);
        var collisionSlug = SlugGenerator.FormatCollisionSlug(longBaseSlug, 1); // suffix "-1" length 2, total 100

        Assert.True(collisionSlug.Length <= SlugGenerator.MaxSlugLength);
        Assert.Matches(SlugRegex, collisionSlug);
        Assert.EndsWith("-1", collisionSlug);

        var largeCounterSlug = SlugGenerator.FormatCollisionSlug(longBaseSlug, 9999); // suffix "-9999" length 5
        Assert.True(largeCounterSlug.Length <= SlugGenerator.MaxSlugLength);
        Assert.Matches(SlugRegex, largeCounterSlug);
        Assert.EndsWith("-9999", largeCounterSlug);
    }
}
