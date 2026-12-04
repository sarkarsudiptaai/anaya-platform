using System.Security.Claims;
using Anaya.Shared.Kernel;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api;

/// <summary>
/// Base for all Procurement controllers. Controllers stay thin: parse input, send the
/// command/query through MediatR ISender, map the Result to HTTP here. No business
/// logic, no direct DbContext use.
///
/// Note: this one carries no [Route] — each controller declares its own explicit
/// route so the hyphenated paths (purchase-orders, goods-receipts,
/// supplier-invoices, three-way-matches, supplier-returns) stay stable; the
/// [controller] token would produce "purchaseorders" / "goodsreceipts" instead.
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
    /// Commands that record who acted (PO approval, mismatch resolution) take it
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
