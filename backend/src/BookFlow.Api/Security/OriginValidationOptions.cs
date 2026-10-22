namespace BookFlow.Api.Security;

public class OriginValidationOptions
{
    public const string SectionName = "Security:OriginValidation";

    public List<string> AllowedOrigins { get; set; } = new()
    {
        "http://localhost:3000",
        "http://127.0.0.1:3000"
    };
}
