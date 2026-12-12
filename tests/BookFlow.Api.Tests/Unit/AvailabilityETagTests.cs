using BookFlow.Api.Formatting;

namespace BookFlow.Api.Tests.Unit;

public class AvailabilityETagTests
{
    [Fact]
    public void FormatAndParsePreserveEveryByte()
    {
        byte[] version = [0, 0, 0, 0, 0, 0, 7, 211];
        Assert.Equal("\"0x00000000000007D3\"", AvailabilityETag.Format(version));
        Assert.Equal(version, AvailabilityETag.Parse(AvailabilityETag.Format(version)));
        Assert.Throws<ArgumentException>(() => AvailabilityETag.Format([1]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("W/\"0x00000000000007D3\"")]
    [InlineData("0x00000000000007D3")]
    [InlineData("\"0x00000000000007G3\"")]
    [InlineData("\"0x00000000000007d3\"")]
    [InlineData("\"0x07D3\"")]
    [InlineData("\"0x00000000000007D3\", \"0x00000000000007D3\"")]
    public void UnsupportedValidatorIsRejected(string? header) => Assert.Null(AvailabilityETag.Parse(header));
}
