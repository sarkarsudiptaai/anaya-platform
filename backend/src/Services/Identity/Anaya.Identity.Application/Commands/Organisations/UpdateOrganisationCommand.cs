using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Organisations;

/// <summary>Updates an organisation's legal/tax details.</summary>
public sealed record UpdateOrganisationCommand(Guid OrganisationId, string? LegalName, string? Gstin, string? Pan)
    : ICommand<OrganisationDto>;

public sealed class UpdateOrganisationCommandValidator : AbstractValidator<UpdateOrganisationCommand>
{
    public UpdateOrganisationCommandValidator()
    {
        RuleFor(x => x.OrganisationId).NotEmpty();
        RuleFor(x => x.LegalName).MaximumLength(200).When(x => x.LegalName is not null);
        RuleFor(x => x.Gstin).MaximumLength(15).When(x => x.Gstin is not null);
        RuleFor(x => x.Pan).MaximumLength(10).When(x => x.Pan is not null);
    }
}

public sealed class UpdateOrganisationCommandHandler
    : IRequestHandler<UpdateOrganisationCommand, Result<OrganisationDto>>
{
    private readonly IRepository<Organisation> _organisations;
    private readonly IUnitOfWork _uow;

    public UpdateOrganisationCommandHandler(IRepository<Organisation> organisations, IUnitOfWork uow)
    {
        _organisations = organisations;
        _uow = uow;
    }

    public async Task<Result<OrganisationDto>> Handle(UpdateOrganisationCommand cmd, CancellationToken ct)
    {
        var organisation = await _organisations.GetByIdAsync(cmd.OrganisationId, ct);
        if (organisation is null)
        {
            return Result<OrganisationDto>.Failure(Errors.NotFound($"Organisation {cmd.OrganisationId}"));
        }

        var updated = organisation.Update(cmd.LegalName, cmd.Gstin, cmd.Pan);
        if (updated.IsFailure)
        {
            return Result<OrganisationDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OrganisationDto>.Success(OrganisationDto.From(organisation));
    }
}
