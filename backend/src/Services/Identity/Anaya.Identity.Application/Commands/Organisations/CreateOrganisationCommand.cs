using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Organisations;

/// <summary>Creates an organisation (legal company) for the current tenant.</summary>
public sealed record CreateOrganisationCommand(string? LegalName, string? Gstin, string? Pan)
    : ICommand<OrganisationDto>;

public sealed class CreateOrganisationCommandValidator : AbstractValidator<CreateOrganisationCommand>
{
    public CreateOrganisationCommandValidator()
    {
        RuleFor(x => x.LegalName).MaximumLength(200).When(x => x.LegalName is not null);
        RuleFor(x => x.Gstin).MaximumLength(15).When(x => x.Gstin is not null);
        RuleFor(x => x.Pan).MaximumLength(10).When(x => x.Pan is not null);
    }
}

public sealed class CreateOrganisationCommandHandler
    : IRequestHandler<CreateOrganisationCommand, Result<OrganisationDto>>
{
    private readonly IRepository<Organisation> _organisations;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public CreateOrganisationCommandHandler(IRepository<Organisation> organisations,
        IUnitOfWork uow, ITenantProvider tenant)
    {
        _organisations = organisations;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<OrganisationDto>> Handle(CreateOrganisationCommand cmd, CancellationToken ct)
    {
        var created = Organisation.Create(_tenant.TenantId, cmd.LegalName, cmd.Gstin, cmd.Pan);
        if (created.IsFailure)
        {
            return Result<OrganisationDto>.Failure(created.Error!);
        }

        var organisation = created.Value!;
        _organisations.Add(organisation);
        await _uow.SaveChangesAsync(ct);
        return Result<OrganisationDto>.Success(OrganisationDto.From(organisation));
    }
}
