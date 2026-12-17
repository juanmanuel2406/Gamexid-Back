using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Api.Controllers;

[ApiController, Route("api/inventory")]
public class InventoryController(GamexidDbContext db) : ControllerBase
{
    private readonly InventoryService service = new(db);

    [HttpGet("stock")]
    public Task<IActionResult> Stock([FromQuery] int branchId, CancellationToken ct, [FromQuery] string? search = null, int page = 1, int pageSize = 100) =>
        service.Stock(User, branchId, ct, search, page, pageSize);

    [HttpGet("movements")]
    public Task<IActionResult> Movements(CancellationToken ct, int? branchId = null, int page = 1, int pageSize = 100) =>
        service.Movements(User, ct, branchId, page, pageSize);

    [HttpPost("receipts")]
    public Task<IActionResult> Receipt(ReceiptRequest request, CancellationToken ct) =>
        service.Receipt(User, request, ct);
}
