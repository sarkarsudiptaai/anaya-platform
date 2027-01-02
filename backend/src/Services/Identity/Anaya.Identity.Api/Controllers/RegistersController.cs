using Anaya.Identity.Application.Commands.Registers;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Registers;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Registers (tills inside a store). There is no dedicated
/// identity.registers.* permission code in the v1 catalog, so these endpoints
/// use identity.stores.manage — registers live inside stores.
/// </summary>
public sealed class RegistersController : ApiControllerBase
{
    private readonly ISender _sender;

    public RegistersController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateRegisterRequest(Guid StoreId, string Code, string Name, decimal OpeningCash);

    public sealed record UpdateRegisterRequest(string Name, decimal OpeningCash);

    [HttpPost]
    [RequirePermission("identity.stores.manage")]
    public async Task<ActionResult<RegisterDto>> Create([FromBody] CreateRegisterRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateRegisterCommand(request.StoreId, request.Code, request.Name, request.OpeningCash), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RegisterDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetRegisterQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<RegisterDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListRegistersQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [RequirePermission("identity.stores.manage")]
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RegisterDto>> Update(Guid id, [FromBody] UpdateRegisterRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateRegisterCommand(id, request.Name, request.OpeningCash), ct);
        return ToActionResult(result);
    }
}
