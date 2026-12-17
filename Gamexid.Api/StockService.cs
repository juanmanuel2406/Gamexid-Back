using Gamexid.Models;
using static Gamexid.Api.Controllers.OperationsController;

namespace Gamexid.Api;

public static class StockService
{
    public static InventoryMovement? Move(SerializedUnit unit, Operation input, int actor)
    {
        var branch = input.BranchId;
        var available = unit.Status == "Available" && unit.CurrentBranchId == branch;
        var movement = new InventoryMovement
        {
            RegisteredByUserId = actor,
            Notes = input.Reason?.Trim(),
            Items = [new InventoryMovementItem { ProductId = unit.ProductId, SerializedUnitId = unit.Id }]
        };
        switch (input.Action)
        {
            case "send" when available && input.Destination != null && input.Destination != branch:
                movement.Type = MovementType.Transfer;
                movement.SourceBranchId = branch;
                movement.DestinationBranchId = unit.InTransitTo = input.Destination;
                unit.Status = "InTransit";
                break;
            case "receive" when unit.Status == "InTransit" && unit.InTransitTo == branch:
                movement.Type = MovementType.Receipt;
                movement.DestinationBranchId = unit.CurrentBranchId = branch;
                unit.InTransitTo = null;
                unit.Status = "Available";
                break;
            case "sale" when available:
                movement.Type = MovementType.Sale;
                unit.Status = "Sold";
                break;
            case "return" when unit.Status == "Sold" && unit.CurrentBranchId == branch:
                movement.Type = MovementType.Return;
                movement.DestinationBranchId = branch;
                unit.Status = "Available";
                break;
            case "supplier" when available:
                movement.Type = MovementType.Return;
                unit.Status = "Returned";
                break;
            case "adjust" when available && !string.IsNullOrWhiteSpace(input.Reason):
                movement.Type = MovementType.Adjustment;
                unit.Status = "Removed";
                break;
            case "restore" when unit.Status == "Removed" && unit.CurrentBranchId == branch && !string.IsNullOrWhiteSpace(input.Reason):
                movement.Type = MovementType.Adjustment;
                movement.DestinationBranchId = branch;
                unit.Status = "Available";
                break;
            default: return null;
        }
        if (movement.DestinationBranchId == null) movement.SourceBranchId = branch;
        unit.Revision = Guid.NewGuid();
        return movement;
    }
}
