using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using static Gamexid.Api.LoginCodes;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Api.Controllers;

public record LoginRequest([Required, MaxLength(160)] string Username, [Required, MaxLength(256)] string Password);


[ApiController, Route("api/access")]
public class AuthController(GamexidDbContext db, IDataProtectionProvider provider) : ControllerBase
{
    private readonly IDataProtector codes = provider.CreateProtector("Gamexid.codes");
    private readonly ITimeLimitedDataProtector devices = provider.CreateProtector("Gamexid.device").ToTimeLimitedDataProtector();
    private string Ip => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    private const string Device = "gx-device";

    private static bool Valid(User user, string password) =>
        user.PasswordHash.StartsWith("$2")
            ? BCrypt.Net.BCrypt.Verify(password, user.PasswordHash)
            : new PasswordHasher<string>().VerifyHashedPassword(user.Username, user.PasswordHash, password) != PasswordVerificationResult.Failed;

    private async Task Save(User? user, string outcome)
    {
        if (user != null) user.Revision = Guid.NewGuid();
        db.LoginEvents.Add(new LoginEvent { UserId = user?.Id, Outcome = outcome, Ip = Ip });
        await db.SaveChangesAsync();
    }

    private async Task<IActionResult> Reject(User? user, string outcome)
    {
        await Save(user, outcome);
        return Unauthorized(new { mensaje = "Acceso denegado. Revisá tus datos." });
    }

    [AllowAnonymous, HttpPost("login"), EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Username == username, ct);
        if (user is not { IsActive: true, Confirmed: true } || user.LockedUntil > DateTime.UtcNow)
            return await Reject(user, "blocked");
        if (!Valid(user, request.Password))
        {
            if (++user.Failures >= 5)
            {
                user.LockedUntil = DateTime.UtcNow.AddMinutes(15);
                user.Failures = 0;
                user.Challenge = null;
            }
            return await Reject(user, "password");
        }
        user.Failures = 0;
        user.Challenge = null;
        if (user.ProtectedTotp == null || Known(user, true)) return await Grant(user, true);
        var challenge = Token();
        user.Challenge = Hash(challenge);
        user.Attempts = 0;
        user.CodeExpiry = DateTime.UtcNow.AddMinutes(10);
        await Save(user, "challenge");
        return Ok(new { challenge });
    }

    public record Verification([Required, StringLength(64)] string Challenge, [Required, StringLength(6)] string Code, bool Remember);

    [AllowAnonymous, HttpPost("verify"), EnableRateLimiting("login")]
    public async Task<IActionResult> Verify(Verification input)
    {
        var hash = Hash(input.Challenge);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Challenge == hash);
        if (user is not { IsActive: true, Confirmed: true } || user.CodeExpiry == null || user.CodeExpiry <= DateTime.UtcNow ||
            user.LockedUntil > DateTime.UtcNow || user.Attempts >= 5)
            return await Reject(user, "expired");
        var valid = user.Role == UserRole.Administrator && user.ProtectedTotp != null
            && CheckTotp(user, user.ProtectedTotp, input.Code);
        if (!valid)
        {
            if (++user.Attempts >= 5)
            {
                user.Challenge = null;
                user.LockedUntil = DateTime.UtcNow.AddMinutes(15);
            }
            return await Reject(user, "code");
        }
        user.Challenge = null;
        return await Grant(user, input.Remember);
    }

    private bool CheckTotp(User user, string secret, string code)
    {
        var key = codes.Unprotect(Convert.FromBase64String(secret));
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        if (step <= user.LastStep || Totp(key, step) != code) return false;
        user.LastStep = step;
        return true;
    }

    private bool Known(User user, bool trusted)
    {
        if (!Request.Cookies.TryGetValue(Device, out var cookie)) return false;
        try
        {
            var value = devices.Unprotect(cookie);
            var prefix = $"{user.Id}:{user.SessionVersion}:";
            return value == prefix + "True" || (!trusted && value == prefix + "False");
        }
        catch (Exception e) when (e is CryptographicException or FormatException) { return false; }
    }

    private async Task<IActionResult> Grant(User user, bool remember)
    {
        if (user.Role != UserRole.Administrator && (user.BranchId == null ||
            !await db.Branches.AnyAsync(b => b.Id == user.BranchId && b.IsActive)))
            return await Reject(user, "branch");
        await Save(user, "success");
        if (user.ProtectedTotp != null && remember)
        {
            var duration = TimeSpan.FromDays(30);
            var cookie = devices.Protect($"{user.Id}:{user.SessionVersion}:{remember}", duration);
            Response.Cookies.Append(Device, cookie, new CookieOptions
            {
                HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Strict, MaxAge = duration, Path = "/"
            });
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim("version", user.SessionVersion.ToString()),
            new Claim(ClaimTypes.Role, user.Role.ToString())
        ], CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Ok(Profile(user));
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var user = await User.ActiveUserAsync(db, ct);
        return user is null ? Unauthorized() : Ok(Profile(user));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private static object Profile(User user) => new { user.Id, user.FullName, user.Username, user.Role, user.BranchId, user.IsActive };

    public record Change([Required, MaxLength(256)] string Current, [Required, MinLength(12), MaxLength(72)] string Password);
    public record Account([Required, MaxLength(120)] string FullName, [Required, MaxLength(160)] string Username,
        UserRole Role, int? BranchId, bool IsActive, [MinLength(12), MaxLength(72)] string? Password = null);

    [HttpPost("password"), EnableRateLimiting("login")]
    public async Task<IActionResult> Password(Change input)
    {
        var user = await User.ActiveUserAsync(db, default);
        if (user == null || !Valid(user, input.Current)) return Forbid();
        return await SetPassword(user, input.Password);
    }

    private static void Revoke(User user)
    {
        user.Challenge = null;
        user.Failures = 0;
        user.LockedUntil = null;
        user.SessionVersion = user.Revision = Guid.NewGuid();
    }

    private async Task<IActionResult> SetPassword(User user, string password)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(password) > 72) return BadRequest();
        db.Attach(user);
        Revoke(user);
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, 12);
        user.Confirmed = true;
        await db.SaveChangesAsync();
        await HttpContext.SignOutAsync();
        return NoContent();
    }

    [Authorize(Roles = "Administrator"), HttpGet("users")]
    public async Task<IActionResult> Users() =>
        Ok((await db.Users.AsNoTracking().OrderBy(u => u.FullName).ToListAsync()).Select(Profile));

    [Authorize(Roles = "Administrator"), HttpPost("users/{id:int?}")]
    public async Task<IActionResult> Edit(Account input, int? id = null)
    {
        if (input.Role is not (UserRole.Administrator or UserRole.Operator)) return BadRequest();
        if (input.Role == UserRole.Operator && !await db.Branches.AnyAsync(b => b.Id == input.BranchId && b.IsActive))
            return BadRequest(new { mensaje = "Seleccioná una sucursal activa." });
        if (id == null && string.IsNullOrWhiteSpace(input.Password)) return BadRequest();
        if (input.Password != null && (string.IsNullOrWhiteSpace(input.Password) ||
            System.Text.Encoding.UTF8.GetByteCount(input.Password) > 72)) return BadRequest();
        var username = input.Username.ToLowerInvariant().Trim();
        if (await db.Users.AnyAsync(u => u.Username == username && u.Id != id)) return Conflict(new { mensaje = "Ese usuario ya existe." });
        var user = id == null ? new User { Username = username, FullName = input.FullName, PasswordHash = "" }
            : await db.Users.FindAsync(id);
        if (user == null) return NotFound();
        if (id?.ToString() == User.FindFirstValue(ClaimTypes.NameIdentifier) || username != user.Username) return Forbid();
        if (id == null) db.Users.Add(user);
        Revoke(user);
        user.FullName = input.FullName.Trim();
        user.IsActive = input.IsActive;
        user.Role = input.Role;
        user.BranchId = input.Role == UserRole.Operator ? input.BranchId : null;
        if (user.Role != UserRole.Administrator) user.ProtectedTotp = null;
        if (input.Password != null)
        {
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(input.Password, 12);
            user.Confirmed = true;
        }
        await db.SaveChangesAsync();
        return Ok(Profile(user));
    }

    public record Enrollment([MaxLength(1024)] string? Challenge, [MaxLength(6)] string Code = "");

    [Authorize(Roles = "Administrator"), HttpPost("totp"), EnableRateLimiting("login")]
    public async Task<IActionResult> Enroll(Enrollment input)
    {
        var user = await User.ActiveUserAsync(db, default);
        if (user == null || user.ProtectedTotp != null) return Forbid();
        var setup = provider.CreateProtector($"setup:{user.Id}:{user.SessionVersion}").ToTimeLimitedDataProtector();
        if (input.Challenge == null)
        {
            var key = RandomNumberGenerator.GetBytes(20);
            var secret = Convert.ToBase64String(codes.Protect(key));
            return Ok(new { key = Base32(key), challenge = setup.Protect(secret, TimeSpan.FromMinutes(10)) });
        }
        string value;
        try { value = setup.Unprotect(input.Challenge); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return BadRequest(); }
        if (!CheckTotp(user, value, input.Code)) return BadRequest();
        db.Attach(user);
        user.ProtectedTotp = value;
        Revoke(user);
        await db.SaveChangesAsync();
        await HttpContext.SignOutAsync();
        return NoContent();
    }
}
