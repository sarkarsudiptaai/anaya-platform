using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Variants;

/// <summary>Creates a variant group. No outbox event (no Variant event exists).</summary>
public sealed record CreateVariantGroupCommand(CreateVariantGroupRequest Request)
    : ICommand<VariantGroupResponse>;

public sealed class CreateVariantGroupCommandValidator : AbstractValidator<CreateVariantGroupCommand>
{
    public CreateVariantGroupCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Description).MaximumLength(500).When(x => x.Request.Description is not null);
    }
}

public sealed class CreateVariantGroupCommandHandler
    : IRequestHandler<CreateVariantGroupCommand, Result<VariantGroupResponse>>
{
    private readonly IVariantGroupRepository _groups;
    private readonly IUnitOfWork _uow;

    public CreateVariantGroupCommandHandler(IVariantGroupRepository groups, IUnitOfWork uow)
    {
        _groups = groups;
        _uow = uow;
    }

    public async Task<Result<VariantGroupResponse>> Handle(CreateVariantGroupCommand cmd, CancellationToken ct)
    {
        var created = Domain.VariantGroup.Create(cmd.Request.Name, cmd.Request.Description);
        if (created.IsFailure)
        {
            return Result<VariantGroupResponse>.Failure(created.Error!);
        }

        var group = created.Value!;
        _groups.Add(group);
        await _uow.SaveChangesAsync(ct);
        return Result<VariantGroupResponse>.Success(VariantGroupResponse.From(group));
    }
}
