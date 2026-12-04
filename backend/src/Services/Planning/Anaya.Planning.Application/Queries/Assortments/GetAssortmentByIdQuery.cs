using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Assortments;

public sealed record GetAssortmentByIdQuery(Guid AssortmentId)
    : IQuery<AssortmentResponse>;

public sealed class GetAssortmentByIdQueryValidator
    : AbstractValidator<GetAssortmentByIdQuery>
{
    public GetAssortmentByIdQueryValidator()
    {
        RuleFor(x => x.AssortmentId).NotEmpty();
    }
}

public sealed class GetAssortmentByIdQueryHandler
    : IRequestHandler<GetAssortmentByIdQuery, Result<AssortmentResponse>>
{
    private readonly IAssortmentRepository _assortments;

    public GetAssortmentByIdQueryHandler(IAssortmentRepository assortments)
    {
        _assortments = assortments;
    }

    public async Task<Result<AssortmentResponse>> Handle(GetAssortmentByIdQuery query,
        CancellationToken ct)
    {
        var assortment = await _assortments.GetByIdAsync(query.AssortmentId, ct);
        if (assortment is null)
        {
            return Result<AssortmentResponse>.Failure(Errors.NotFound("Assortment"));
        }

        return Result<AssortmentResponse>.Success(AssortmentResponse.From(assortment));
    }
}
