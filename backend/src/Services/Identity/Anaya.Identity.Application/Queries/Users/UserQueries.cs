using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Users;

public sealed record GetUserQuery(Guid UserId) : IQuery<UserDto>;

public sealed class GetUserQueryValidator : AbstractValidator<GetUserQuery>
{
    public GetUserQueryValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
    }
}

public sealed class GetUserQueryHandler : IRequestHandler<GetUserQuery, Result<UserDto>>
{
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly ITenantProvider _tenant;

    public GetUserQueryHandler(IUserRepository users, IRoleRepository roles, ITenantProvider tenant)
    {
        _users = users;
        _roles = roles;
        _tenant = tenant;
    }

    public async Task<Result<UserDto>> Handle(GetUserQuery query, CancellationToken ct)
    {
        var withRoles = await _users.GetWithRolesAsync(query.UserId, _tenant.TenantId, ct);
        if (withRoles is null)
        {
            return Result<UserDto>.Failure(Errors.NotFound($"User {query.UserId}"));
        }

        var roleCodes = withRoles.Roles.Select(r => r.Code).ToList();
        var permissions = await _roles.GetPermissionCodesForRolesAsync(
            withRoles.Roles.Select(r => r.Id), _tenant.TenantId, ct);
        return Result<UserDto>.Success(UserDto.From(withRoles.User, roleCodes, permissions));
    }
}

/// <summary>
/// Paged user list, optionally searching email / full name. Roles and permissions
/// are NOT loaded per row in the list (that would be one query per user); the
/// single-user Get query carries them.
/// </summary>
public sealed record ListUsersQuery(PaginationParams Paging, string? Search) : IQuery<PagedResult<UserDto>>;

public sealed class ListUsersQueryValidator : AbstractValidator<ListUsersQuery>
{
    public ListUsersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListUsersQueryHandler : IRequestHandler<ListUsersQuery, Result<PagedResult<UserDto>>>
{
    private readonly IUserRepository _users;

    public ListUsersQueryHandler(IUserRepository users)
    {
        _users = users;
    }

    public async Task<Result<PagedResult<UserDto>>> Handle(ListUsersQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        var page = search is null
            ? await _users.ListAsync(null, query.Paging, ct)
            : await _users.ListAsync(
                u => u.Email.Contains(search) || (u.FullName != null && u.FullName.Contains(search)),
                query.Paging, ct);
        return Result<PagedResult<UserDto>>.Success(new PagedResult<UserDto>(
            page.Items.Select(u => UserDto.From(u)).ToList(), page.Page, page.PageSize, page.Total));
    }
}
