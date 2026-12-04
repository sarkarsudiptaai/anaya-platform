using Anaya.Pos.Application;
using Anaya.Pos.Application.Commands.Sales;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Pos.Api.Controllers;

/// <summary>
/// Sale payment status updates. Writes need pos.write. A payment's status
/// moves AUTHORISED → CAPTURED (or FAILED / REFUNDED); payments are added
/// through the sale (POST /api/sales/{id}/payments) and listed there too.
/// </summary>
[Route("api/sale-payments")]
public sealed class SalePaymentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public SalePaymentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpPut("{id:guid}/status")]
    [RequirePermission("pos.write")]
    public async Task<ActionResult<SalePaymentResponse>> UpdateStatus(Guid id,
        [FromBody] UpdateSalePaymentStatusRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateSalePaymentStatusCommand(id, request), ct);
        return ToActionResult(result);
    }
}
