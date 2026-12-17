using System.Security.Claims;
using Gamexid.Api.Controllers;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Gamexid.Tests;

public class InventoryRegressionTests
{
    [Theory]
    [InlineData("ab", "ab", 0)]
    [InlineData(" sku1 ", "SKU1", 1)]
    [InlineData("sku1", "X-SKU1-A", .9)]
    [InlineData("1234567", "123456x", 6.0 / 7)]
    [InlineData("1234567", "12345xy", 0)]
    [InlineData("12345678", "123456xy", .75)]
    [InlineData("12345678", "12345xyz", 0)]
    [InlineData("ABCDEF", "ABDEF", 5.0 / 6)]
    [InlineData("ABDEF", "ABCDEF", 5.0 / 6)]
    public void ProductScoreKeepsTheSameThresholds(string code, string candidate, double expected)
    {
        Assert.Equal(expected, ProductMatching.Score(code, candidate), 10);
    }

    [Theory]
    [InlineData("7", true, 200)]
    [InlineData("7", false, 401)]
    [InlineData("8", true, 401)]
    [InlineData("invalid", true, 401)]
    public async Task ProfileRequiresAnActiveUser(string id, bool active, int status)
    {
        await using var db = CreateDatabase();
        db.Users.Add(new User { Id = 7, FullName = "Test", Username = "test@example.invalid", PasswordHash = "", IsActive = active });
        await db.SaveChangesAsync();
        var controller = new AuthController(db, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider()) { ControllerContext = Context(id) };
        var result = await controller.Me(default);
        if (status == 200) Assert.IsType<OkObjectResult>(result);
        else Assert.IsType<UnauthorizedResult>(result);
    }

    [Theory]
    [InlineData(UserRole.Operator, 403)]
    [InlineData(UserRole.Manager, 403)]
    [InlineData(UserRole.Administrator, 400)]
    public async Task CatalogChecksPermissionsBeforeLookingUpAnUnknownBranch(UserRole role, int expected)
    {
        await using var db = CreateDatabase();
        db.Users.Add(new User { Id = 7, FullName = "Test", Username = "test@example.invalid", PasswordHash = "", BranchId = 1, Role = role });
        await db.SaveChangesAsync();
        var controller = new CatalogController(db, null!) { ControllerContext = Context("7") };
        var result = await controller.Products(2, default);
        if (expected == 403) Assert.IsType<ForbidResult>(result);
        else Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task OrderCountsEachPhysicalUnitOnce()
    {
        await using var db = await ReceiptDatabase();
        var controller = new OrdersController(db) { ControllerContext = Context("7") };
        var id = Guid.NewGuid();
        const string ean = "7790000000011";
        var line = new CreateOrderLineDto(ean, "MEM", "Memoria", 2, null, null, null);
        var request = new CreateOrderDto(id, "QA-01", 1, DateTime.UtcNow, "pedido.pdf", [line]);
        var created = Assert.IsType<ObjectResult>(await controller.Create(request, default));
        Assert.Equal(201, created.StatusCode);
        var order = await db.Orders.SingleAsync();
        Assert.Equal("Pending", order.Status);
        var lineId = Assert.Single(order.Lines).Id;
        Task<IActionResult> Scan(string serial) => controller.SaveSerial(id, new SaveSerialDto(lineId, serial), default);

        Assert.IsType<BadRequestObjectResult>(await Scan(ean));
        Assert.IsType<BadRequestObjectResult>(await Scan("mem"));
        Assert.IsType<OkObjectResult>(await Scan("sn-01"));
        Assert.IsType<OkObjectResult>(await Scan(" SN-01 "));
        Assert.Equal("Partial", order.Status);
        Assert.Equal(1, await db.SerializedUnits.CountAsync());
        Assert.Equal(1, await db.InventoryMovements.CountAsync());

        Assert.IsType<OkObjectResult>(await Scan("SN-02"));
        Assert.Equal("Received", order.Status);
        Assert.IsType<ConflictObjectResult>(await Scan("SN-03"));
        Assert.Equal(2, await db.SerializedUnits.CountAsync());
        Assert.Equal(2, await db.SerializedUnits.CountAsync(x => x.OrderItemId != null));
        Assert.Equal(2, await db.InventoryMovements.CountAsync());
        Assert.All(await db.InventoryMovements.ToListAsync(), m =>
        {
            Assert.Equal(7, m.RegisteredByUserId);
            Assert.Equal(1, m.DestinationBranchId);
        });
    }

    [Fact]
    public void ManualReceiptValidatesSerialsAndQuantities()
    {
        var product = new Product { Id = 1, Name = "Memoria", Sku = "MEM", Ean = "7790000000011", RequiresSerialNumber = true };
        ReceiptRequest Receipt(params string[] serials) => new(1, null, [new ReceiptLine(1, 2, serials, true)]);

        Assert.Null(ReceiptValidation.Validate(Receipt("A", "B"), [product], []));
        Assert.NotNull(ReceiptValidation.Validate(Receipt("A"), [product], []));
        Assert.NotNull(ReceiptValidation.Validate(Receipt("A", " a "), [product], []));
        Assert.NotNull(ReceiptValidation.Validate(Receipt("A", "B"), [product], ["b"]));
    }

    [Theory]
    [InlineData("-1", "ARS", false)]
    [InlineData("10.001", "ARS", false)]
    [InlineData("10", null, false)]
    [InlineData("10", "EUR", false)]
    [InlineData("10000000000000000", "USD", false)]
    [InlineData("9999999999999999.99", "ARS", true)]
    [InlineData("10.12", "USD", true)]
    [InlineData(null, null, true)]
    public async Task OrderChecksAmountsAndCurrency(string? amount, string? currency, bool valid)
    {
        await using var db = await ReceiptDatabase();
        var controller = new OrdersController(db) { ControllerContext = Context("7") };
        decimal? price = amount == null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var line = new CreateOrderLineDto("7790000000011", "MEM", "Memoria", 1, price, price, currency);
        var request = new CreateOrderDto(Guid.NewGuid(), "QA-02", 1, DateTime.UtcNow, null, [line]);
        var result = await controller.Create(request, default);
        if (valid) Assert.Equal(201, Assert.IsType<ObjectResult>(result).StatusCode);
        else Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(valid ? 1 : 0, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task ReceiptTracksSerialsIndividuallyAndOtherProductsByQuantity()
    {
        await using var db = await ReceiptDatabase();
        db.Products.AddRange(
            new Product { Id = 1, Name = "Memoria", Sku = "MEM", Ean = "7790000000011", RequiresSerialNumber = true },
            new Product { Id = 2, Name = "Cable", Sku = "CAB", Ean = "7790000000022" });
        await db.SaveChangesAsync();
        var controller = new InventoryController(db) { ControllerContext = Context("7") };
        var request = new ReceiptRequest(1, null, [new(1, 2, ["a", "b"], true), new(2, 5, [], false)]);
        Assert.IsType<OkObjectResult>(await controller.Receipt(request, default));
        var movement = await db.InventoryMovements.Include(x => x.Items).SingleAsync();
        Assert.Equal(3, movement.Items.Count);
        Assert.Equal(2, movement.Items.Count(i => i.ProductId == 1 && i.SerializedUnitId != null && i.Quantity == 1));
        Assert.Equal(5, movement.Items.Single(i => i.ProductId == 2 && i.SerializedUnitId == null).Quantity);
        Assert.IsType<ConflictObjectResult>(await controller.Receipt(request, default));
        Assert.Equal(1, await db.InventoryMovements.CountAsync());
    }

    [Theory]
    [InlineData(UserRole.Operator, true, false)]
    [InlineData(UserRole.Manager, true, false)]
    [InlineData(UserRole.Administrator, false, false)]
    [InlineData(UserRole.Administrator, true, true)]
    public async Task OnlyActiveAdministratorsCanCreateBranches(UserRole role, bool active, bool allowed)
    {
        await using var db = await ReceiptDatabase();
        var user = await db.Users.SingleAsync();
        user.Role = role;
        user.IsActive = active;
        await db.SaveChangesAsync();

        var controller = new BranchesController(db) { ControllerContext = Context("7") };
        var result = await controller.Create(new CreateBranchRequest("QA", "Prueba", null), default);

        if (allowed) Assert.IsType<CreatedResult>(result);
        else Assert.IsType<ForbidResult>(result);
        Assert.Equal(allowed, await db.Branches.AnyAsync(branch => branch.Code == "QA"));
    }

    [Fact]
    public async Task ReceiptChecksTheUserBeforeValidatingItems()
    {
        await using var db = await ReceiptDatabase();
        var controller = new InventoryController(db) { ControllerContext = Context("7") };
        var empty = new ReceiptRequest(1, null, []);
        Assert.IsType<BadRequestObjectResult>(await controller.Receipt(empty, default));

        var user = await db.Users.SingleAsync();
        user.IsActive = false;
        await db.SaveChangesAsync();
        Assert.IsType<UnauthorizedResult>(await controller.Receipt(empty, default));
        Assert.Empty(db.InventoryMovements);
    }

    private static async Task<GamexidDbContext> ReceiptDatabase()
    {
        var options = new DbContextOptionsBuilder<GamexidDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new GamexidDbContext(options);
        db.Users.Add(new User { Id = 7, FullName = "Test", Username = "test@example.invalid", PasswordHash = "", BranchId = 1 });
        db.Branches.Add(new Branch { Id = 1, Code = "DEP-CENTRAL", Name = "Test" });
        await db.SaveChangesAsync();
        return db;
    }

    private static GamexidDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<GamexidDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static ControllerContext Context(string id) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], "test"))
        }
    };
}
