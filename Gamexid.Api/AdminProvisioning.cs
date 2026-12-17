using Gamexid.Models;
using Gamexid.Services;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Services;

public static class AdminProvisioning
{
    public static async Task CreateAsync(GamexidDbContext db)
    {
        if (await db.Users.AnyAsync()) throw new InvalidOperationException("Ya existen usuarios. No se sobrescriben cuentas.");
        Console.Write("Usuario del administrador: ");
        var username = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
        Console.Write("Nombre: ");
        var name = (Console.ReadLine() ?? "").Trim();
        Console.Write("Contraseña (entrada oculta): ");
        var password = "";
        if (Console.IsInputRedirected) password = Console.ReadLine() ?? "";
        else
        {
            ConsoleKeyInfo key;
            while ((key = Console.ReadKey(true)).Key != ConsoleKey.Enter)
                if (key.Key == ConsoleKey.Backspace) password = password.Length > 0 ? password[..^1] : "";
                else if (!char.IsControl(key.KeyChar)) password += key.KeyChar;
            Console.WriteLine();
        }
        if (string.IsNullOrWhiteSpace(username) ||
            username.Length > 160 || name.Length is < 1 or > 120 || password.Length < 12 || System.Text.Encoding.UTF8.GetByteCount(password) > 72)
            throw new InvalidOperationException("Revisá usuario, nombre y contraseña (mínimo 12 caracteres, máximo 72 bytes).");
        db.Users.Add(new User { Username = username, Confirmed = true, FullName = name, PasswordHash = BCrypt.Net.BCrypt.HashPassword(password), Role = UserRole.Administrator });
        await db.SaveChangesAsync();
        Console.WriteLine("Administrador creado.");
    }
}
