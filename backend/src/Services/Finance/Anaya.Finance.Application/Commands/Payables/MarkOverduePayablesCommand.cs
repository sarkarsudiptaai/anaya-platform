using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Finance.Application.Commands.Payables;

/// <summary>
/// Sweep: marks every OPEN or PARTIAL payable whose due date has passed
/// OVERDUE. Returns the number marked. Run on a schedule (or manually) —
/// a payable never goes overdue on its own. No outbox event: the overdue
/// state is derived from the due date, and no other service reacts to it.
/// </summary>
public sealed record MarkOverduePayablesCommand : ICommand<int>;

public sealed class MarkOverduePayablesCommandHandler
    : IRequestHandler<MarkOverduePayablesCommand, Result<int>>
{
    private readonly IPayableRepository _payables;
    private readonly IUnitOfWork _uow;

    public MarkOverduePayablesCommandHandler(IPayableRepository payables, IUnitOfWork uow)
    {
        _payables = payables;
        _uow = uow;
    }

    public async Task<Result<int>> Handle(MarkOverduePayablesCommand cmd,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var due = await _payables.ListAsync(p =>
                (p.Status == Domain.Payable.Open || p.Status == Domain.Payable.Partial)
                && p.DueDate < today,
            new PaginationParams(1, 100), ct);

        var marked = 0;
        foreach (var payable in due.Items)
        {
            if (payable.MarkOverdue().IsFailure)
            {
                continue;
            }

            marked++;
        }

        if (marked > 0)
        {
            await _uow.SaveChangesAsync(ct);
        }

        return Result<int>.Success(marked);
    }
}
