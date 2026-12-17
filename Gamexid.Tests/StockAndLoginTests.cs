using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Security.Claims;
using Gamexid.Api;
using Gamexid.Api.Controllers;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Gamexid.Tests;

public class StockAndLoginTests
{
    [Fact]
    public void TransferRequiresReceiptBeforeSale()
    {
        var unit = new SerializedUnit { SerialNumber = "GX", CurrentBranchId = 1 };
        InventoryMovement? Move(int branch, string action, int? to = null, string? reason = null) =>
            StockService.Move(unit, new(branch, "GX", action, to, reason), 1);

        Assert.Null(Move(2, "sale"));
        Assert.Null(Move(1, "send", 1));
        Assert.Equal(MovementType.Transfer, Move(1, "send", 2)!.Type);
        Assert.Null(Move(1, "sale"));
        Assert.Null(Move(1, "receive"));
        Assert.NotNull(Move(2, "receive"));
        Assert.Equal(2, unit.CurrentBranchId);
        Assert.Null(Move(2, "receive"));
        Assert.NotNull(Move(2, "sale"));
        Assert.Null(Move(2, "sale"));
        Assert.NotNull(Move(2, "return"));
        Assert.Null(Move(2, "adjust"));
        Assert.NotNull(Move(2, "adjust", null, "Rotura"));
        Assert.Null(Move(2, "sale"));
        Assert.NotNull(Move(2, "restore", null, "Corrección"));
        Assert.NotNull(Move(2, "supplier"));
        Assert.Null(Move(2, "sale"));
    }

    [Fact]
    public void AuthenticatorMatchesStandardVector()
    {
        var key = Encoding.ASCII.GetBytes("12345678901234567890");
        Assert.Equal("287082", LoginCodes.Totp(key, 1));
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", LoginCodes.Base32(key));
    }

    [Fact]
    public async Task InternalAccountNeedsValidCredentialsAndAnActiveBranch()
    {
        await using var db = new GamexidDbContext(new DbContextOptionsBuilder<GamexidDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        await using var container = services.BuildServiceProvider();
        var auth = new AuthController(db, container.GetRequiredService<IDataProtectionProvider>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = container } }
        };
        auth.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "99"), new Claim(ClaimTypes.Role, "Administrator")
        ], "test"));
        var input = new AuthController.Account("Test", "Demo Test", UserRole.Administrator, null, true, LoginCodes.Token());
        Assert.IsType<OkObjectResult>(await auth.Edit(input));
        Assert.IsType<ConflictObjectResult>(await auth.Edit(input with { Username = "DEMO TEST" }));
        var login = new LoginRequest("  DEMO test ", input.Password!);
        Assert.IsType<OkObjectResult>(await auth.Login(login, default));
        Assert.Contains(auth.Response.Headers.SetCookie, h => h!.Contains("Cookies"));
        var user = await db.Users.SingleAsync();
        user.IsActive = false;
        await db.SaveChangesAsync();
        Assert.IsType<UnauthorizedObjectResult>(await auth.Login(login, default));
        user.IsActive = true;
        user.Role = UserRole.Operator;
        await db.SaveChangesAsync();
        Assert.IsType<UnauthorizedObjectResult>(await auth.Login(login, default));
    }

    [Fact]
    public async Task FiveBadPasswordsLockAnAccount()
    {
        await using var db = new GamexidDbContext(new DbContextOptionsBuilder<GamexidDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var auth = new AuthController(db, new EphemeralDataProtectionProvider())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var login = new LoginRequest("qa", LoginCodes.Token());
        var user = new User { FullName = "QA", Username = login.Username, PasswordHash = BCrypt.Net.BCrypt.HashPassword(login.Password, 4), Confirmed = true };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        for (int i = 0; i < 5; i++)
            Assert.IsType<UnauthorizedObjectResult>(await auth.Login(login with { Password = "incorrect" }, default));
        Assert.True(user.LockedUntil > DateTime.UtcNow);
        Assert.IsType<UnauthorizedObjectResult>(await auth.Login(login, default));
    }
}
