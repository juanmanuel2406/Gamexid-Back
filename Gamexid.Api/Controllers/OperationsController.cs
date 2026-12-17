using System.ComponentModel.DataAnnotations;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Api.Controllers;

[ApiController, Route("api/inventory")]
public class OperationsController(GamexidDbContext db) : ControllerBase
{
    public record Operation(int BranchId, [MaxLength(100)] string Serial, [MaxLength(20)] string Action,
        int? Destination, [MaxLength(300)] string? Reason);

    [HttpPost("operations")]
    public async Task<IActionResult> Apply(Operation input, CancellationToken ct)
    {
        var actor = await User.ActiveUserAsync(db, ct);
        if (actor == null || !actor.CanAccessBranch(input.BranchId)) return Forbid();
        if (!await Active(input.BranchId, ct)) return BadRequest();
        var serial = input.Serial.Trim().ToUpperInvariant();
        var unit = await db.SerializedUnits.SingleOrDefaultAsync(u => u.SerialNumber == serial, ct);
        if (unit == null) return NotFound(new { mensaje = "Serial desconocido." });
        if (input.Action == "send" && (input.Destination == null || input.Destination == input.BranchId ||
            !await Active(input.Destination.Value, ct))) return BadRequest(new { mensaje = "Revisá el destino." });
        var movement = StockService.Move(unit, input, actor.Id);
        if (movement == null) return Conflict(new { mensaje = "Revisá el estado del serial, la sede y el motivo." });
        db.InventoryMovements.Add(movement);
        await db.SaveChangesAsync(ct);
        return Ok(new { movement.Id, unit.Status });
    }

    private Task<bool> Active(int id, CancellationToken ct) =>
        db.Branches.AnyAsync(b => b.Id == id && b.IsActive, ct);

    [HttpGet("transit")]
    public async Task<IActionResult> Transit(int branchId, CancellationToken ct)
    {
        var actor = await User.ActiveUserAsync(db, ct);
        if (actor == null || !actor.CanAccessBranch(branchId)) return Forbid();
        return Ok(await db.SerializedUnits.Where(u => u.InTransitTo == branchId)
            .Select(u => u.SerialNumber).ToListAsync(ct));
    }

    [HttpGet("history")]
    public async Task<IActionResult> History([MaxLength(100)] string serial, CancellationToken ct)
    {
        var actor = await User.ActiveUserAsync(db, ct);
        if (actor == null) return Forbid();
        var code = serial.Trim().ToUpperInvariant();
        var query = from item in db.InventoryMovementItems
                    join unit in db.SerializedUnits on item.SerializedUnitId equals unit.Id
                    join move in db.InventoryMovements on item.InventoryMovementId equals move.Id
                    where unit.SerialNumber == code
                    select move;
        if (actor.Role != UserRole.Administrator)
        {
            if (actor.BranchId == null) return Forbid();
            query = query.Where(x => x.SourceBranchId == actor.BranchId || x.DestinationBranchId == actor.BranchId);
        }
        return Ok(await query.OrderBy(x => x.Id).ToListAsync(ct));
    }

    public record CountRequest(int BranchId, [MaxLength(StockRules.MaxUnits)] string[] Serials);

    [HttpPost("count")]
    public async Task<IActionResult> Count(CountRequest input, CancellationToken ct)
    {
        var actor = await User.ActiveUserAsync(db, ct);
        if (actor == null || !actor.CanAccessBranch(input.BranchId)) return Forbid();
        if (input.Serials.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 100)) return BadRequest();
        var scanned = input.Serials.Select(x => x.Trim().ToUpperInvariant()).ToArray();
        if (scanned.Distinct().Count() != scanned.Length) return BadRequest(new { mensaje = "Serial repetido." });
        var expected = await db.SerializedUnits.Where(u => u.CurrentBranchId == input.BranchId && u.Status == "Available")
            .Select(u => u.SerialNumber).ToListAsync(ct);
        return Ok(new { missing = expected.Except(scanned), extra = scanned.Except(expected) });
    }
}
