using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Gamexid.Api.Controllers;

[ApiController]
public class ClientErrorsController(ILogger<ClientErrorsController> logger) : ControllerBase
{
    public record Report([RegularExpression(@"^/[a-z-]{0,48}$")] string Route,
        [RegularExpression(@"^[A-Za-z]{1,48}$")] string Kind);

    [HttpPost("api/client-errors"), EnableRateLimiting("client-errors")]
    public IActionResult Log(Report report)
    {
        logger.LogWarning("Error Angular {Kind} en {Route}", report.Kind, report.Route);
        return NoContent();
    }
}
