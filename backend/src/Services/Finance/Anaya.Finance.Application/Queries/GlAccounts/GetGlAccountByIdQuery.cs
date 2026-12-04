using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.GlAccounts;

public sealed record GetGlAccountByIdQuery(Guid GlAccountId) : IQuery<GlAccountResponse>;

public sealed class GetGlAccountByIdQueryValidator : AbstractValidator<GetGlAccountByIdQuery>
{
    public GetGlAccountByIdQueryValidator()
    {
        RuleFor(x => x.GlAccountId).NotEmpty();
    }
}

public sealed class GetGlAccountByIdQueryHandler
    : IRequestHandler<GetGlAccountByIdQuery, Result<GlAccountResponse>>
{
    private readonly IGlAccountRepository _accounts;

    public GetGlAccountByIdQueryHandler(IGlAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<GlAccountResponse>> Handle(GetGlAccountByIdQuery query,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(query.GlAccountId, ct);
        if (account is null)
        {
            return Result<GlAccountResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        return Result<GlAccountResponse>.Success(GlAccountResponse.From(account));
    }
}
