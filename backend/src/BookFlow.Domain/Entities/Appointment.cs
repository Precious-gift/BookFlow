using BookFlow.Domain.Enums;

namespace BookFlow.Domain.Entities;

public class Appointment
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid ServiceId { get; set; }
    public string ReferenceCode { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Pending;
    public string ServiceNameSnapshot { get; set; } = string.Empty;
    public decimal ServicePriceSnapshot { get; set; }
    public int ServiceDurationSnapshot { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // Navigation properties
    public Business Business { get; set; } = null!;
    public Customer Customer { get; set; } = null!;
    public Service Service { get; set; } = null!;
}
