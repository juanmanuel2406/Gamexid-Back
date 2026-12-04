using Gamexid.Services;
using Gamexid.Models;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Gamexid.Api.Controllers;

[ApiController, Route("api/documents")]
public class DocumentsController(PdfInvoiceExtractor extractor, GamexidDbContext db, GamingCityApi catalog) : ControllerBase
{
    [HttpPost("extract"), EnableRateLimiting("pdf")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 11 * 1024 * 1024)]
    public async Task<IActionResult> Extract(IFormFile file, CancellationToken ct, [FromForm] int? branchId = null)
    {
        if (file.Length is < 5 or > PdfInvoiceExtractor.MaxBytes || !file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { mensaje = "Seleccioná un PDF de hasta 10 MB." });
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        try {
            var result = extractor.Extract(buffer.ToArray(), ct);
            if (branchId != null) {
                if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
                var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
                if (user == null) return Unauthorized();
                if (user.Role != UserRole.Administrator && user.BranchId != branchId) return Forbid();
                var branch = await db.Branches.AsNoTracking().SingleOrDefaultAsync(b => b.Id == branchId && b.IsActive, ct);
                if (branch == null) return BadRequest(new { mensaje = "Seleccioná una sucursal activa." });
                try {
                    var codes = result.Lines.SelectMany(l => new[] { l.Ean, l.Sku ?? "", l.Expected == null && l.Ean.Length == 14 ? l.Ean[..13] : "" }).Where(c => c.Length > 0).Distinct().ToArray();
                    var products = codes.Length == 0 ? [] : await catalog.FindCodes(codes, catalog.ForGamexidBranch(branch.Code).Id, ct);
                    result = result with { Lines = result.Lines.Select(line => {
                        var matches = products.Where(p => new[] { p.Code, p.Sku, p.SupplierCode }.Any(code => code.Length > 0 &&
                            (code.Equals(line.Ean, StringComparison.OrdinalIgnoreCase) || code.Equals(line.Sku, StringComparison.OrdinalIgnoreCase)))).ToArray();
                        if (matches.Length == 0 && line.Expected == null && line.Ean.Length == 14 && line.UnitPrice > 0 && line.Total > 0) {
                            var prefix = line.Ean[..13];
                            var possible = products.Where(p => p.Code == prefix || p.Sku == prefix || p.SupplierCode == prefix).ToArray();
                            var quantity = line.Total.Value / line.UnitPrice.Value;
                            if (possible.Length == 1 && quantity is > 0 and < 10 && quantity == decimal.Truncate(quantity) && line.Ean.EndsWith(((int)quantity).ToString()))
                                return line with { CatalogStatus = "suggestion", CatalogName = possible[0].Name, SuggestedEan = prefix, SuggestedQuantity = quantity,
                                    Warnings = [.. line.Warnings, "El código podría incluir la cantidad al final. Confirmá la sugerencia contra el PDF y el catálogo."] };
                        }
                        return line with { CatalogStatus = matches.Length == 1 ? "exact" : matches.Length == 0 ? "missing" : "ambiguous",
                            CatalogName = matches.Length == 1 ? matches[0].Name : null };
                    }).ToArray() };
                } catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested) {
                    result = result with { Warnings = [.. result.Warnings, "No se pudo cotejar el catálogo de la sucursal. La lectura del PDF se conserva; reintentá la verificación."] };
                }
            }
            return Ok(result);
        }
        catch (InvalidDataException e) { return UnprocessableEntity(new { mensaje = e.Message }); }
        catch (Exception e) when (e is not OperationCanceledException && e is not OutOfMemoryException)
        {
            return UnprocessableEntity(new { mensaje = "No se pudo interpretar el PDF. Puede estar protegido, dañado o tener un formato no compatible." });
        }
    }
}
