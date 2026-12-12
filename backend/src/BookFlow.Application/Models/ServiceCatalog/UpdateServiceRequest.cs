namespace BookFlow.Application.Models.ServiceCatalog;

public sealed class UpdateServiceRequest
{
    public string? Name { get; set; }
    public int? DurationMinutes { get; set; }
    public decimal? Price { get; set; }
    public bool? IsActive { get; set; }
}
