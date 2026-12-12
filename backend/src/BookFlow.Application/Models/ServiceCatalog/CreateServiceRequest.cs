namespace BookFlow.Application.Models.ServiceCatalog;

public sealed class CreateServiceRequest
{
    public string? Name { get; set; }
    public int? DurationMinutes { get; set; }
    public decimal? Price { get; set; }
    public bool? IsActive { get; set; }
}
