using System.ComponentModel.DataAnnotations;

namespace Gamexid.Models;

public class InventoryMovementItem
{
    public int Id { get; set; }
    public int InventoryMovementId { get; set; }
    public int ProductId { get; set; }
    public int? SerializedUnitId { get; set; }
    public int Quantity { get; set; } = 1;
}
