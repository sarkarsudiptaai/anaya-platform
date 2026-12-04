using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.IntegrationConfigs;

public sealed record GetIntegrationConfigByIdQuery(Guid IntegrationConfigId)
    : IQuery<IntegrationConfigResponse>;

public sealed class GetIntegrationConfigByIdQueryValidator
    : AbstractValidator<GetIntegrationConfigByIdQuery>
{
    public GetIntegrationConfigByIdQueryValidator()
    {
        RuleFor(x => x.IntegrationConfigId).NotEmpty();
    }
}

public sealed class GetIntegrationConfigByIdQueryHandler
    : IRequestHandler<GetIntegrationConfigByIdQuery, Result<IntegrationConfigResponse>>
{
    private readonly IIntegrationConfigRepository _configs;

    public GetIntegrationConfigByIdQueryHandler(IIntegrationConfigRepository configs)
    {
        _configs = configs;
    }

    public async Task<Result<IntegrationConfigResponse>> Handle(
        GetIntegrationConfigByIdQuery query, CancellationToken ct)
    {
        var config = await _configs.GetByIdAsync(query.IntegrationConfigId, ct);
        if (config is null)
        {
            return Result<IntegrationConfigResponse>.Failure(
                Errors.NotFound("IntegrationConfig"));
        }

        return Result<IntegrationConfigResponse>.Success(
            IntegrationConfigResponse.From(config));
    }
}
