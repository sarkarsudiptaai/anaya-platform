using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Ledger;

public sealed record GetLedgerEntryByIdQuery(Guid LedgerId) : IQuery<InventoryLedgerResponse>;

public sealed class GetLedgerEntryByIdQueryValidator : AbstractValidator<GetLedgerEntryByIdQuery>
{
    public GetLedgerEntryByIdQueryValidator()
    {
        RuleFor(x => x.LedgerId).NotEmpty();
    }
}

public sealed class GetLedgerEntryByIdQueryHandler : IRequestHandler<GetLedgerEntryByIdQuery, Result<InventoryLedgerResponse>>
{
    private readonly IInventoryLedgerRepository _ledger;

    public GetLedgerEntryByIdQueryHandler(IInventoryLedgerRepository ledger)
    {
        _ledger = ledger;
    }

    public async Task<Result<InventoryLedgerResponse>> Handle(GetLedgerEntryByIdQuery query, CancellationToken ct)
    {
        var entry = await _ledger.GetByIdAsync(query.LedgerId, ct);
        if (entry is null)
        {
            return Result<InventoryLedgerResponse>.Failure(Errors.NotFound("InventoryLedger"));
        }

        return Result<InventoryLedgerResponse>.Success(InventoryLedgerResponse.From(entry));
    }
}
