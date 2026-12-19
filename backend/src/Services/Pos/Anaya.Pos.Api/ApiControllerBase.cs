using System.Security.Claims;
using Anaya.Pos.Application;
using Anaya.Shared.Kernel;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api;

/// <summary>
/// Base for all POS controllers. Controllers stay thin: parse input, send the
/// command/query through MediatR ISender, map the Result to HTTP here. No business
/// logic, no direct DbContext use.
///
/// Note: this one carries no [Route] — each controller declares its own explicit
/// route so the hyphenated paths (day-sessions, sale-lines, offline-sync) stay
/// stable; the [controller] token would produce "daysessions" instead.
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

    /// <summary>
    /// The authenticated user's id, from the JWT "sub" claim (mapped to
    /// <see cref="ClaimTypes.NameIdentifier"/> by the token handler — check both).
    /// Commands that record who acted (transfer approval, pick assignment) take it
    /// from the caller, never from the request body. A missing/unusable claim is
    /// a 401: the caller is authenticated, but we cannot record who acted.
    /// </summary>
    protected Result<Guid> CurrentUserId()
    {
        var sub = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(sub, out var id) && id != Guid.Empty
            ? Result<Guid>.Success(id)
            : Result<Guid>.Failure(Errors.Unauthorized("The authenticated user has no usable id claim."));
    }

    /// <summary>The actor from JWT claims (sub/perm/store_id), never the body.</summary>
    protected PosActor? CurrentActor() => HttpContextActorProvider.FromClaims(User);

    /// <summary>Validates the manager step-up approver token header, if any.</summary>
    protected Result<PosActor?> Approver(ApproverTokenValidator validator)
    {
        var tenantClaim = User.FindFirst("tenant_id")?.Value;
        var tenantId = Guid.TryParse(tenantClaim, out var parsed) ? parsed : Guid.Empty;
        return validator.Validate(Request, tenantId);
    }

    protected ActionResult ToErrorResult(Error error)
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
