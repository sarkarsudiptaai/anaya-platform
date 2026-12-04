using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Variants;

/// <summary>Creates one SKU variant inside a group. No outbox event (no Variant event exists).</summary>
public sealed record CreateSkuVariantCommand(Guid VariantGroupId, CreateSkuVariantRequest Request)
    : ICommand<SkuVariantResponse>;

public sealed class CreateSkuVariantCommandValidator : AbstractValidator<CreateSkuVariantCommand>
{
    public CreateSkuVariantCommandValidator()
    {
        RuleFor(x => x.VariantGroupId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.AttributeName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.AttributeValue).MaximumLength(500).When(x => x.Request.AttributeValue is not null);
    }
}

public sealed class CreateSkuVariantCommandHandler
    : IRequestHandler<CreateSkuVariantCommand, Result<SkuVariantResponse>>
{
    private readonly IVariantGroupRepository _groups;
    private readonly ISkuRepository _skus;
    private readonly ISkuVariantRepository _variants;
    private readonly IUnitOfWork _uow;

    public CreateSkuVariantCommandHandler(IVariantGroupRepository groups, ISkuRepository skus,
        ISkuVariantRepository variants, IUnitOfWork uow)
    {
        _groups = groups;
        _skus = skus;
        _variants = variants;
        _uow = uow;
    }

    public async Task<Result<SkuVariantResponse>> Handle(CreateSkuVariantCommand cmd, CancellationToken ct)
    {
        if (!await _groups.ExistsAsync(g => g.Id == cmd.VariantGroupId, ct))
        {
            return Result<SkuVariantResponse>.Failure(Errors.NotFound($"Variant group {cmd.VariantGroupId} was not found."));
        }

        if (!await _skus.ExistsAsync(s => s.Id == cmd.Request.SkuId, ct))
        {
            return Result<SkuVariantResponse>.Failure(Errors.Validation("SKU does not exist."));
        }

        var created = Domain.SkuVariant.Create(cmd.VariantGroupId, cmd.Request.SkuId,
            cmd.Request.AttributeName, cmd.Request.AttributeValue);
        if (created.IsFailure)
        {
            return Result<SkuVariantResponse>.Failure(created.Error!);
        }

        var variant = created.Value!;
        _variants.Add(variant);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SkuVariantResponse>.Failure(
                Errors.Conflict("This SKU already has a variant with that attribute in this group."));
        }

        return Result<SkuVariantResponse>.Success(SkuVariantResponse.From(variant));
    }
}
