using System.Security.Claims;
using Gamexid.Models;
using Gamexid.Services;
using Microsoft.EntityFrameworkCore;

namespace Gamexid.Api.Controllers;

internal static class CurrentUser
{
    public static async Task<User?> ActiveUserAsync(this ClaimsPrincipal principal, GamexidDbContext db, CancellationToken ct)
    {
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return null;

        return await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id && user.IsActive, ct);
    }

    public static bool CanAccessBranch(this User user, int branchId) =>
        user.Role == UserRole.Administrator || user.BranchId == branchId;
}
