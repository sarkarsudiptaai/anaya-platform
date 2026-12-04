using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Roles;

public sealed record GetRoleQuery(Guid RoleId) : IQuery<RoleDto>;

public sealed class GetRoleQueryValidator : AbstractValidator<GetRoleQuery>
{
    public GetRoleQueryValidator()
    {
        RuleFor(x => x.RoleId).NotEmpty();
    }
}

public sealed class GetRoleQueryHandler : IRequestHandler<GetRoleQuery, Result<RoleDto>>
{
    private readonly IRoleRepository _roles;

    public GetRoleQueryHandler(IRoleRepository roles)
    {
        _roles = roles;
    }

    public async Task<Result<RoleDto>> Handle(GetRoleQuery query, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(query.RoleId, ct);
        return role is null
            ? Result<RoleDto>.Failure(Errors.NotFound($"Role {query.RoleId}"))
            : Result<RoleDto>.Success(RoleDto.From(role));
    }
}

public sealed record ListRolesQuery(PaginationParams Paging) : IQuery<PagedResult<RoleDto>>;

public sealed class ListRolesQueryValidator : AbstractValidator<ListRolesQuery>
{
    public ListRolesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListRolesQueryHandler : IRequestHandler<ListRolesQuery, Result<PagedResult<RoleDto>>>
{
    private readonly IRoleRepository _roles;

    public ListRolesQueryHandler(IRoleRepository roles)
    {
        _roles = roles;
    }

    public async Task<Result<PagedResult<RoleDto>>> Handle(ListRolesQuery query, CancellationToken ct)
    {
        var page = await _roles.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<RoleDto>>.Success(new PagedResult<RoleDto>(
            page.Items.Select(RoleDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record GetRolePermissionsQuery(Guid RoleId) : IQuery<IReadOnlyList<PermissionDto>>;

public sealed class GetRolePermissionsQueryValidator : AbstractValidator<GetRolePermissionsQuery>
{
    public GetRolePermissionsQueryValidator()
    {
        RuleFor(x => x.RoleId).NotEmpty();
    }
}

public sealed class GetRolePermissionsQueryHandler
    : IRequestHandler<GetRolePermissionsQuery, Result<IReadOnlyList<PermissionDto>>>
{
    private readonly IRoleRepository _roles;

    public GetRolePermissionsQueryHandler(IRoleRepository roles)
    {
        _roles = roles;
    }

    public async Task<Result<IReadOnlyList<PermissionDto>>> Handle(GetRolePermissionsQuery query,
        CancellationToken ct)
    {
        if (await _roles.GetByIdAsync(query.RoleId, ct) is null)
        {
            return Result<IReadOnlyList<PermissionDto>>.Failure(Errors.NotFound($"Role {query.RoleId}"));
        }

        var permissions = await _roles.GetPermissionsAsync(query.RoleId, ct);
        return Result<IReadOnlyList<PermissionDto>>.Success(
            permissions.Select(PermissionDto.From).ToList());
    }
}
