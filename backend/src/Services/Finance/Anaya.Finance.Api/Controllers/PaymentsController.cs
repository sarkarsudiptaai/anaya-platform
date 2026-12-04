using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.Payments;
using Anaya.Finance.Application.Queries.Payments;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Payments: a payment against one payable or one receivable (never both,
/// never neither). Reads need finance.read, writes need finance.write.
/// A payment is append-only — there is no update or delete; a correction is
/// a new payment or a reversal through the journal. Recording a payment
/// recomputes the parent payable/receivable status (OPEN → PARTIAL → PAID)
/// in the same unit of work.
/// </summary>
[Route("api/payments")]
public sealed class PaymentsController : ApiControllerBase
{
    private readonly ISender _sender;

    public PaymentsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PagedResult<PaymentResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? payableId = null, [FromQuery] Guid? receivableId = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListPaymentsQuery(new PaginationParams(page, pageSize), payableId,
                receivableId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<PaymentResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetPaymentByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<PaymentResponse>> Create(
        [FromBody] CreatePaymentRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreatePaymentCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
