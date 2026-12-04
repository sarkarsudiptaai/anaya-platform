using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Permissions;

public sealed record ListPermissionsQuery(PaginationParams Paging) : IQuery<PagedResult<PermissionDto>>;

public sealed class ListPermissionsQueryValidator : AbstractValidator<ListPermissionsQuery>
{
    public ListPermissionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListPermissionsQueryHandler
    : IRequestHandler<ListPermissionsQuery, Result<PagedResult<PermissionDto>>>
{
    private readonly IRepository<Permission> _permissions;

    public ListPermissionsQueryHandler(IRepository<Permission> permissions)
    {
        _permissions = permissions;
    }

    public async Task<Result<PagedResult<PermissionDto>>> Handle(ListPermissionsQuery query,
        CancellationToken ct)
    {
        var page = await _permissions.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<PermissionDto>>.Success(new PagedResult<PermissionDto>(
            page.Items.Select(PermissionDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
