using Anaya.Shared.Kernel;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api;

/// <summary>
/// Base for all Catalog controllers. Controllers stay thin: parse input, send the
/// command/query through MediatR ISender, map the Result to HTTP here. No business
/// logic, no direct DbContext use.
///
/// Note: unlike Identity's base, this one carries no [Route] — each controller
/// declares its own explicit route so the hyphenated paths (tax-slabs,
/// variant-groups) stay identical to the v1 minimal-API routes; the [controller]
/// token would produce "taxslabs" / "variantgroups" instead.
/// </summary>
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected ActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return ToErrorResult(result.Error!);
    }

    protected ActionResult ToActionResult(Result result)
    {
        if (result.IsSuccess)
        {
            return NoContent();
        }

        return ToErrorResult(result.Error!);
    }

    private ActionResult ToErrorResult(Error error)
    {
        var statusCode = error.Code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "conflict" => StatusCodes.Status409Conflict,
            "validation" => StatusCodes.Status400BadRequest,
            "unauthorized" => StatusCodes.Status401Unauthorized,
            "forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status500InternalServerError,
        };
        return Problem(detail: error.Message, statusCode: statusCode);
    }
}
