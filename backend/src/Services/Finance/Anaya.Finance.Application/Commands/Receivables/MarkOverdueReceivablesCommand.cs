using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Finance.Application.Commands.Receivables;

/// <summary>
/// Sweep: marks every OPEN or PARTIAL receivable whose due date has passed
/// OVERDUE. Returns the number marked. Run on a schedule (or manually) —
/// a receivable never goes overdue on its own. No outbox event: the overdue
/// state is derived from the due date, and no other service reacts to it.
/// </summary>
public sealed record MarkOverdueReceivablesCommand : ICommand<int>;

public sealed class MarkOverdueReceivablesCommandHandler
    : IRequestHandler<MarkOverdueReceivablesCommand, Result<int>>
{
    private readonly IReceivableRepository _receivables;
    private readonly IUnitOfWork _uow;

    public MarkOverdueReceivablesCommandHandler(IReceivableRepository receivables,
        IUnitOfWork uow)
    {
        _receivables = receivables;
        _uow = uow;
    }

    public async Task<Result<int>> Handle(MarkOverdueReceivablesCommand cmd,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var due = await _receivables.ListAsync(r =>
                (r.Status == Domain.Receivable.Open || r.Status == Domain.Receivable.Partial)
                && r.DueDate < today,
            new PaginationParams(1, 100), ct);

        var marked = 0;
        foreach (var receivable in due.Items)
        {
            if (receivable.MarkOverdue().IsFailure)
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
