using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class SerializedUnit
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    [MaxLength(100)] public required string SerialNumber { get; set; }
    public int? CurrentBranchId { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "Available";
    public int? OrderItemId { get; set; }
    public DateTime? ScannedDate { get; set; }
    public int? InTransitTo { get; set; }
    [ConcurrencyCheck] public Guid Revision { get; set; }
}
