using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Receivables;

public sealed record GetReceivableByIdQuery(Guid ReceivableId) : IQuery<ReceivableResponse>;

public sealed class GetReceivableByIdQueryValidator
    : AbstractValidator<GetReceivableByIdQuery>
{
    public GetReceivableByIdQueryValidator()
    {
        RuleFor(x => x.ReceivableId).NotEmpty();
    }
}

public sealed class GetReceivableByIdQueryHandler
    : IRequestHandler<GetReceivableByIdQuery, Result<ReceivableResponse>>
{
    private readonly IReceivableRepository _receivables;

    public GetReceivableByIdQueryHandler(IReceivableRepository receivables)
    {
        _receivables = receivables;
    }

    public async Task<Result<ReceivableResponse>> Handle(GetReceivableByIdQuery query,
        CancellationToken ct)
    {
        var receivable = await _receivables.GetByIdAsync(query.ReceivableId, ct);
        if (receivable is null)
        {
            return Result<ReceivableResponse>.Failure(Errors.NotFound("Receivable"));
        }

        return Result<ReceivableResponse>.Success(ReceivableResponse.From(receivable));
    }
}
