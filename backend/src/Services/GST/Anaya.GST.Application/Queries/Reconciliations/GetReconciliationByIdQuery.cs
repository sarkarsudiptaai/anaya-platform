using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.Reconciliations;

public sealed record GetReconciliationByIdQuery(Guid ReconciliationId)
    : IQuery<ReconciliationResponse>;

public sealed class GetReconciliationByIdQueryValidator
    : AbstractValidator<GetReconciliationByIdQuery>
{
    public GetReconciliationByIdQueryValidator()
    {
        RuleFor(x => x.ReconciliationId).NotEmpty();
    }
}

public sealed class GetReconciliationByIdQueryHandler
    : IRequestHandler<GetReconciliationByIdQuery, Result<ReconciliationResponse>>
{
    private readonly IReconciliationRepository _reconciliations;

    public GetReconciliationByIdQueryHandler(IReconciliationRepository reconciliations)
    {
        _reconciliations = reconciliations;
    }

    public async Task<Result<ReconciliationResponse>> Handle(
        GetReconciliationByIdQuery query, CancellationToken ct)
    {
        var reconciliation = await _reconciliations.GetByIdAsync(
            query.ReconciliationId, ct);
        if (reconciliation is null)
        {
            return Result<ReconciliationResponse>.Failure(Errors.NotFound("Reconciliation"));
        }

        return Result<ReconciliationResponse>.Success(
            ReconciliationResponse.From(reconciliation));
    }
}
