using System.Security.Claims;
using Gamexid.Api.Controllers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gamexid.Api;

public class OrderService(GamexidDbContext db)
{
    private IQueryable<Order> FullOrders() => db.Orders.Include(x => x.Lines).ThenInclude(x => x.Serials);
    private static bool Text(string? value, int max, bool required = true) =>
        value != null && (!required || !string.IsNullOrWhiteSpace(value)) && value.Length <= max && !value.Any(char.IsControl);

    private static bool ValidAmount(decimal? amount) =>
        amount is null || (amount is >= 0 and <= 9999999999999999.99m && decimal.Round(amount.Value, 2) == amount);

    private static bool ValidLine(CreateOrderLineDto? line)
    {
        if (line is null || !Text(line.Name, 180) || !Text(line.Sku ?? "", 40, false)) return false;
        if (!Text(line.Ean, 14) || !Regex.IsMatch(line.Ean, @"^(?:\d{8}|\d{12,14})$")) return false;
        if (line.Expected is < 1 or > 10000 || !ValidAmount(line.UnitPrice) || !ValidAmount(line.Total)) return false;

        return line.Currency is "ARS" or "USD" ||
            (line.Currency is null && line.UnitPrice is null && line.Total is null);
    }

    public async Task<IActionResult> List(ClaimsPrincipal principal, CancellationToken ct, int page = 1, int pageSize = 20,
        int? branchId = null, string? status = null, string? search = null)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor is null) return new UnauthorizedResult();
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 ||
            (status != null && status is not ("Pending" or "Partial" or "Received")) ||
            (search != null && !Text(search, 100, false))) return new BadRequestObjectResult(new { mensaje = "Filtros inválidos." });
        var query = FullOrders().AsNoTracking();
        if (actor.Role != UserRole.Administrator) query = query.Where(x => x.BranchId == actor.BranchId);
        if (branchId != null) query = query.Where(x => x.BranchId == branchId);
        if (status != null) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Reference.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Created).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new OkObjectResult(new OrderPageDto(items.Select(View).ToArray(), total, page, pageSize));
    }

    public async Task<IActionResult> Create(ClaimsPrincipal principal, CreateOrderDto dto, CancellationToken ct)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor is null) return new UnauthorizedResult();
        if (!actor.CanAccessBranch(dto.BranchId)) return new ForbidResult();
        if (dto.Id == Guid.Empty || !Text(dto.Reference, 100) ||
            !Text(dto.FileName ?? "", 255, false) || dto.Created == default ||
            dto.Created > DateTime.UtcNow.AddDays(1) ||
            dto.Lines is null || dto.Lines.Length is < 1 or > StockRules.MaxLines ||
            dto.Lines.Any(line => !ValidLine(line)) ||
            dto.Lines.Select(l => l.Ean).Distinct().Count() != dto.Lines.Length)
            return new BadRequestObjectResult(new { mensaje = "Revisá documento, EAN, cantidades, moneda y precios (máximo dos decimales)." });
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(dto)));
        var existing = await FullOrders().AsNoTracking().FirstOrDefaultAsync(x => x.Id == dto.Id, ct);
        if (existing != null)
            return existing.CreatedByUserId == actor.Id && existing.RequestHash == hash
                ? new OkObjectResult(View(existing)) : new ConflictObjectResult(new { mensaje = "El identificador ya pertenece a otro pedido. Recargá la lista." });
        if (!await db.Branches.AnyAsync(x => x.Id == dto.BranchId && x.IsActive, ct))
            return new BadRequestObjectResult(new { mensaje = "Sucursal inexistente o inactiva." });
        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var order = new Order { Id = dto.Id, Reference = dto.Reference.Trim(),
                BranchId = dto.BranchId, Created = dto.Created.ToUniversalTime(), CreatedByUserId = actor.Id,
                FileName = dto.FileName ?? "", RequestHash = hash };
            foreach (var line in dto.Lines)
            {
                var sku = string.IsNullOrWhiteSpace(line.Sku) ? line.Ean : line.Sku.Trim().ToUpperInvariant();
                var product = await db.Products.FirstOrDefaultAsync(x => x.Ean == line.Ean, ct);
                if (product == null)
                {
                    if (await db.Products.AnyAsync(x => x.Sku == sku, ct))
                        return new ConflictObjectResult(new { mensaje = "El SKU ya corresponde a otro EAN." });
                    product = new Product { Ean = line.Ean, Sku = sku, Name = line.Name.Trim(), RequiresSerialNumber = true };
                    db.Products.Add(product);
                    await db.SaveChangesAsync(ct);
                }
                else if (!product.IsActive || (!string.IsNullOrWhiteSpace(line.Sku) && !product.Sku.Equals(sku, StringComparison.OrdinalIgnoreCase)))
                    return new ConflictObjectResult(new { mensaje = "El EAN/SKU no coincide con un producto activo." });
                order.Lines.Add(new OrderItem { ProductId = product.Id, Ean = product.Ean, Sku = product.Sku,
                    Name = line.Name.Trim(), Expected = line.Expected, UnitPrice = line.UnitPrice, Total = line.Total, Currency = line.Currency });
            }
            db.Orders.Add(order);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new ObjectResult(View(order)) { StatusCode = 201 };
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            return new ConflictObjectResult(new { mensaje = "Documento o producto duplicado. Recargá antes de reintentar; no se guardó parcialmente." });
        }
    }

    public async Task<IActionResult> SaveSerial(ClaimsPrincipal principal, Guid id, SaveSerialDto dto, CancellationToken ct)
    {
        var actor = await principal.ActiveUserAsync(db, ct);
        if (actor is null) return new UnauthorizedResult();
        if (!Text(dto.Serial, 100)) return new BadRequestObjectResult(new { mensaje = "Ingresá un serial de hasta 100 caracteres." });
        var serial = dto.Serial.Trim().ToUpperInvariant();
        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var order = await FullOrders().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (order == null) return new NotFoundResult();
            if (!actor.CanAccessBranch(order.BranchId)) return new ForbidResult();
            var line = order.Lines.FirstOrDefault(x => x.Id == dto.OrderItemId);
            if (line == null) return new BadRequestObjectResult(new { mensaje = "La línea no pertenece al pedido." });
            if (serial == line.Ean || serial.Equals(line.Sku, StringComparison.OrdinalIgnoreCase))
                return new BadRequestObjectResult(new { mensaje = "Se leyó el EAN/SKU en lugar del número de serie." });
            if (line.Serials.Any(x => x.SerialNumber == serial)) return new OkObjectResult(View(order));
            if (line.Serials.Count >= line.Expected) return new ConflictObjectResult(new { mensaje = "La cantidad pedida ya está completa." });
            if (await db.SerializedUnits.AnyAsync(x => x.SerialNumber == serial, ct))
                return new ConflictObjectResult(new { mensaje = "El serial ya está registrado en inventario; no se duplicó la recepción." });
            if (!await db.Branches.AnyAsync(x => x.Id == order.BranchId && x.IsActive, ct) ||
                !await db.Products.AnyAsync(x => x.Id == line.ProductId && x.IsActive, ct))
                return new ConflictObjectResult(new { mensaje = "Sucursal o producto inactivo." });
            var unit = new SerializedUnit { ProductId = line.ProductId, SerialNumber = serial, CurrentBranchId = order.BranchId };
            db.SerializedUnits.Add(unit);
            await db.SaveChangesAsync(ct);
            unit.ScannedDate = DateTime.UtcNow;
            line.Serials.Add(unit);
            order.Status = order.Lines.All(x => x.Serials.Count == x.Expected) ? "Received" : "Partial";
            order.Version = Guid.NewGuid();
            db.InventoryMovements.Add(new InventoryMovement { Type = MovementType.Receipt,
                DestinationBranchId = order.BranchId, RegisteredByUserId = actor.Id, Notes = "Pedido " + order.Reference,
                Items = [new InventoryMovementItem { ProductId = line.ProductId, SerializedUnitId = unit.Id, Quantity = 1 }] });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new OkObjectResult(View(order));
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            return new ConflictObjectResult(new { mensaje = "Otro dispositivo actualizó el pedido o el serial. Recargá y reintentá." });
        }
    }

    private static OrderResponseDto View(Order o) => new(o.Id, o.Reference, o.BranchId,
        DateTime.SpecifyKind(o.Created, DateTimeKind.Utc), o.FileName, o.Status,
        o.Lines.OrderBy(x => x.Id).Select(l => new OrderLineResponseDto(l.Id, l.ProductId, l.Ean, l.Sku, l.Name,
            l.Expected, l.Serials.Count, l.UnitPrice, l.Total, l.Currency,
            l.Serials.OrderBy(s => s.Id).Select(s => new SerialResponseDto(s.Id, s.SerialNumber, "Received",
                DateTime.SpecifyKind(s.ScannedDate!.Value, DateTimeKind.Utc))).ToArray())).ToArray());
}
