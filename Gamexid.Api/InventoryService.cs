using System.Security.Claims;
using Gamexid.Api.Controllers;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Api;

public class InventoryService(GamexidDbContext db)
{
    public async Task<IActionResult> Stock(ClaimsPrincipal principal, int branchId, CancellationToken ct, string? search = null, int page = 1, int pageSize = 100)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor == null) return new UnauthorizedResult();
        if (!actor.CanAccessBranch(branchId)) return new ForbidResult();
        if (page is < 1 or > 100000 || pageSize is < 1 or > 200) return new BadRequestResult();
        if (branchId <= 0 || !await db.Branches.AnyAsync(b => b.Id == branchId && b.IsActive, ct))
            return new BadRequestObjectResult(new { mensaje = "Seleccioná una sucursal activa." });
        var term = search?.Trim() ?? "";
        if (term.Length > StockRules.MaxSearch || term.Any(char.IsControl))
            return new BadRequestObjectResult(new { mensaje = "La búsqueda admite hasta 100 caracteres." });
        var products = db.Products.AsNoTracking().Where(p => p.IsActive);
        if (term.Length > 0)
            products = products.Where(p => p.Name.Contains(term) || p.Ean.StartsWith(term) ||
                p.Sku.StartsWith(term) || db.SerializedUnits.Any(u => u.ProductId == p.Id &&
                    u.CurrentBranchId == branchId && u.SerialNumber.StartsWith(term)));
        var rows = await products.OrderBy(p => p.Name).ThenBy(p => p.Id).Skip((page - 1) * pageSize).Take(pageSize).Select(p => new {
            p.Id, p.Name, p.Sku, p.Ean, p.RequiresSerialNumber, p.IsActive, BranchId = branchId,
            Stock = p.RequiresSerialNumber
                ? db.SerializedUnits.Count(u => u.ProductId == p.Id && u.CurrentBranchId == branchId && u.Status == "Available")
                : (from item in db.InventoryMovementItems
                   join movement in db.InventoryMovements on item.InventoryMovementId equals movement.Id
                   where item.ProductId == p.Id && item.SerializedUnitId == null &&
                       (movement.DestinationBranchId == branchId || movement.SourceBranchId == branchId)
                   select (movement.DestinationBranchId == branchId ? item.Quantity : 0) -
                       (movement.SourceBranchId == branchId ? item.Quantity : 0)).Sum()
        }).ToListAsync(ct);
        return new OkObjectResult(rows);
    }

    public async Task<IActionResult> Movements(ClaimsPrincipal principal, CancellationToken ct, int? branchId = null, int page = 1, int pageSize = 100)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor == null) return new UnauthorizedResult();
        if (page is < 1 or > 100000 || pageSize is < 1 or > 200) return new BadRequestResult();
        if (actor.Role != UserRole.Administrator) {
            if (branchId.HasValue && branchId != actor.BranchId) return new ForbidResult();
            branchId = actor.BranchId;
            if (branchId == null) return new ForbidResult();
        }
        if (branchId.HasValue && !await db.Branches.AnyAsync(b => b.Id == branchId && b.IsActive, ct))
            return new BadRequestObjectResult(new { mensaje = "Seleccioná una sucursal activa." });
        var query = db.InventoryMovements.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (branchId.HasValue) query = query.Where(x => x.SourceBranchId == branchId || x.DestinationBranchId == branchId);
        var list = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new OkObjectResult(list.Select(View));
    }

    public async Task<IActionResult> Receipt(ClaimsPrincipal principal, ReceiptRequest request, CancellationToken ct)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor is null) return new UnauthorizedResult();
        if (!actor.CanAccessBranch(request.DestinationBranchId)) return new ForbidResult();

        if (!await db.Branches.AnyAsync(b => b.Id == request.DestinationBranchId && b.IsActive && b.Code == StockRules.Depot, ct))
            return new BadRequestObjectResult(new { mensaje = "El destino del ingreso debe ser Morón (Depósito Central)." });
        if (!ReceiptValidation.HasValidItems(request))
            return new BadRequestObjectResult(new { mensaje = "Agregá entre 1 y 100 productos." });
        var ids = request.Items.Select(i => i.ProductId).Distinct().ToArray();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        var requestedSerials = request.Items
            .SelectMany(item => item.Serials ?? [])
            .Where(serial => serial != null)
            .Select(serial => serial.Trim().ToUpperInvariant())
            .ToArray();
        if (requestedSerials.Length > StockRules.MaxUnits) return new BadRequestObjectResult(new { mensaje = "El ingreso admite hasta 10000 seriales." });
        var existingSerials = await db.SerializedUnits
            .Where(unit => requestedSerials.Contains(unit.SerialNumber))
            .Select(unit => unit.SerialNumber)
            .ToListAsync(ct);
        var validation = ReceiptValidation.Validate(request, products, existingSerials);
        if (validation != null) return new ConflictObjectResult(new { mensaje = validation });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var movement = new InventoryMovement {
            Type = MovementType.Receipt, DestinationBranchId = request.DestinationBranchId,
            RegisteredByUserId = actor.Id, Notes = request.Notes?.Trim()
        };
        var newUnits = request.Items.SelectMany(i => i.Serials.Select(serial => new SerializedUnit {
            ProductId = i.ProductId, SerialNumber = serial.Trim().ToUpperInvariant(), CurrentBranchId = request.DestinationBranchId
        })).ToList();
        db.SerializedUnits.AddRange(newUnits);
        try
        {
            await db.SaveChangesAsync(ct);
            var unitsByProduct = newUnits.ToLookup(unit => unit.ProductId);
            foreach (var item in request.Items)
            {
                if (!item.RequiresSerialNumber)
                {
                    movement.Items.Add(new InventoryMovementItem { ProductId = item.ProductId, Quantity = item.Quantity });
                    continue;
                }

                foreach (var unit in unitsByProduct[item.ProductId])
                    movement.Items.Add(new InventoryMovementItem { ProductId = item.ProductId, SerializedUnitId = unit.Id, Quantity = 1 });
            }
            db.InventoryMovements.Add(movement);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return new ConflictObjectResult(new { mensaje = "No se registró el ingreso. Revisá si algún serial acaba de ingresarse desde otro dispositivo." });
        }
        return new OkObjectResult(View(movement));
    }

    private static object View(InventoryMovement m) => new {
        m.Id,
        type = m.Type switch
        {
            MovementType.Receipt => "Ingreso",
            MovementType.Transfer => "Transferencia",
            MovementType.Sale => "Venta",
            MovementType.Return => "Devolución",
            _ => "Ajuste"
        },
        m.SourceBranchId, m.DestinationBranchId, m.RegisteredByUserId, m.CreatedAtUtc, m.Notes, m.Items
    };
}
