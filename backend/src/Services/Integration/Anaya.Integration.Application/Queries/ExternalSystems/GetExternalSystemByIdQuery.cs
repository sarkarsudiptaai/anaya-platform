using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ExternalSystems;

public sealed record GetExternalSystemByIdQuery(Guid ExternalSystemId)
    : IQuery<ExternalSystemResponse>;

public sealed class GetExternalSystemByIdQueryValidator
    : AbstractValidator<GetExternalSystemByIdQuery>
{
    public GetExternalSystemByIdQueryValidator()
    {
        RuleFor(x => x.ExternalSystemId).NotEmpty();
    }
}

public sealed class GetExternalSystemByIdQueryHandler
    : IRequestHandler<GetExternalSystemByIdQuery, Result<ExternalSystemResponse>>
{
    private readonly IExternalSystemRepository _systems;

    public GetExternalSystemByIdQueryHandler(IExternalSystemRepository systems)
    {
        _systems = systems;
    }

    public async Task<Result<ExternalSystemResponse>> Handle(
        GetExternalSystemByIdQuery query, CancellationToken ct)
    {
        var system = await _systems.GetByIdAsync(query.ExternalSystemId, ct);
        if (system is null)
        {
            return Result<ExternalSystemResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        return Result<ExternalSystemResponse>.Success(
            ExternalSystemResponse.From(system));
    }
}
