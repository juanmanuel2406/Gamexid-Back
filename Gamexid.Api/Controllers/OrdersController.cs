using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gamexid.Api.Controllers;

[ApiController, Route("api/orders")]
public class OrdersController(GamexidDbContext db) : ControllerBase
{
    private readonly OrderService service = new(db);

    [HttpGet]
    public Task<IActionResult> List(CancellationToken ct, int page = 1, int pageSize = 20,
        int? branchId = null, string? status = null, string? search = null) =>
        service.List(User, ct, page, pageSize, branchId, status, search);

    [HttpPost]
    public Task<IActionResult> Create(CreateOrderDto dto, CancellationToken ct) =>
        service.Create(User, dto, ct);

    [HttpPost("{id:guid}/serials")]
    public Task<IActionResult> SaveSerial(Guid id, SaveSerialDto dto, CancellationToken ct) =>
        service.SaveSerial(User, id, dto, ct);
}
