using Anaya.Shared.Kernel;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api;

/// <summary>
/// Base for all Identity controllers. Controllers stay thin: parse input, send the
/// command/query through MediatR ISender, map the Result to HTTP here. No business
/// logic, no direct DbContext use.
/// </summary>
[ApiController]
[Route("api/[controller]")]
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
