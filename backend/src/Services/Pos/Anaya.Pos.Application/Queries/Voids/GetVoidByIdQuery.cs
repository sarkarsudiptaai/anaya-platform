using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Voids;

public sealed record GetVoidByIdQuery(Guid VoidId) : IQuery<VoidResponse>;

public sealed class GetVoidByIdQueryValidator : AbstractValidator<GetVoidByIdQuery>
{
    public GetVoidByIdQueryValidator()
    {
        RuleFor(x => x.VoidId).NotEmpty();
    }
}

public sealed class GetVoidByIdQueryHandler
    : IRequestHandler<GetVoidByIdQuery, Result<VoidResponse>>
{
    private readonly IVoidRepository _voids;

    public GetVoidByIdQueryHandler(IVoidRepository voids)
    {
        _voids = voids;
    }

    public async Task<Result<VoidResponse>> Handle(GetVoidByIdQuery query,
        CancellationToken ct)
    {
        var voidRecord = await _voids.GetByIdAsync(query.VoidId, ct);
        if (voidRecord is null)
        {
            return Result<VoidResponse>.Failure(Errors.NotFound("Void"));
        }

        return Result<VoidResponse>.Success(VoidResponse.From(voidRecord));
    }
}
