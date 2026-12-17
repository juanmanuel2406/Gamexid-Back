using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class InventoryMovement
{
    public int Id { get; set; }
    public MovementType Type { get; set; }
    public int? SourceBranchId { get; set; }
    public int? DestinationBranchId { get; set; }
    public int? RegisteredByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public ICollection<InventoryMovementItem> Items { get; set; } = new List<InventoryMovementItem>();
}
