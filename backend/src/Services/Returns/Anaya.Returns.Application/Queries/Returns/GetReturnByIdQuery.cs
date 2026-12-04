using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Returns;

/// <summary>One return by id.</summary>
public sealed record GetReturnByIdQuery(Guid ReturnId) : IQuery<ReturnResponse>;

public sealed class GetReturnByIdQueryValidator : AbstractValidator<GetReturnByIdQuery>
{
    public GetReturnByIdQueryValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
    }
}

public sealed class GetReturnByIdQueryHandler
    : IRequestHandler<GetReturnByIdQuery, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;

    public GetReturnByIdQueryHandler(IReturnRepository returns)
    {
        _returns = returns;
    }

    public async Task<Result<ReturnResponse>> Handle(GetReturnByIdQuery query,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(query.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnResponse>.Failure(Errors.NotFound("Return"));
        }

        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
