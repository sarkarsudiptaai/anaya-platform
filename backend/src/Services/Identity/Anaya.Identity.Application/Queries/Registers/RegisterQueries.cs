using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Registers;

public sealed record GetRegisterQuery(Guid RegisterId) : IQuery<RegisterDto>;

public sealed class GetRegisterQueryValidator : AbstractValidator<GetRegisterQuery>
{
    public GetRegisterQueryValidator()
    {
        RuleFor(x => x.RegisterId).NotEmpty();
    }
}

public sealed class GetRegisterQueryHandler : IRequestHandler<GetRegisterQuery, Result<RegisterDto>>
{
    private readonly IRepository<Register> _registers;

    public GetRegisterQueryHandler(IRepository<Register> registers)
    {
        _registers = registers;
    }

    public async Task<Result<RegisterDto>> Handle(GetRegisterQuery query, CancellationToken ct)
    {
        var register = await _registers.GetByIdAsync(query.RegisterId, ct);
        return register is null
            ? Result<RegisterDto>.Failure(Errors.NotFound($"Register {query.RegisterId}"))
            : Result<RegisterDto>.Success(RegisterDto.From(register));
    }
}

public sealed record ListRegistersQuery(PaginationParams Paging) : IQuery<PagedResult<RegisterDto>>;

public sealed class ListRegistersQueryValidator : AbstractValidator<ListRegistersQuery>
{
    public ListRegistersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListRegistersQueryHandler : IRequestHandler<ListRegistersQuery, Result<PagedResult<RegisterDto>>>
{
    private readonly IRepository<Register> _registers;

    public ListRegistersQueryHandler(IRepository<Register> registers)
    {
        _registers = registers;
    }

    public async Task<Result<PagedResult<RegisterDto>>> Handle(ListRegistersQuery query, CancellationToken ct)
    {
        var page = await _registers.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<RegisterDto>>.Success(new PagedResult<RegisterDto>(
            page.Items.Select(RegisterDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
