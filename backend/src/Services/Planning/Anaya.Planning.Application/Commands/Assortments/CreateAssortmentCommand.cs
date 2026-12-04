using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Planning.Application.Commands.Assortments;

/// <summary>
/// Lists a SKU at a store, effective from a date. One listing per
/// (store, SKU) per tenant — a duplicate returns 409. Emits
/// <c>AssortmentListed</c>.
/// </summary>
public sealed record CreateAssortmentCommand(CreateAssortmentRequest Request)
    : ICommand<AssortmentResponse>;

public sealed class CreateAssortmentCommandValidator : AbstractValidator<CreateAssortmentCommand>
{
    public CreateAssortmentCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
    }
}

public sealed class CreateAssortmentCommandHandler
    : IRequestHandler<CreateAssortmentCommand, Result<AssortmentResponse>>
{
    private readonly IAssortmentRepository _assortments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateAssortmentCommandHandler(IAssortmentRepository assortments,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _assortments = assortments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AssortmentResponse>> Handle(CreateAssortmentCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _assortments.ExistsAsync(a => a.StoreId == request.StoreId
            && a.SkuId == request.SkuId, ct))
        {
            return Result<AssortmentResponse>.Failure(Errors.Conflict(
                "This SKU is already listed at this store."));
        }

        var created = Domain.Assortment.Create(request.StoreId, request.SkuId,
            request.EffectiveFrom);
        if (created.IsFailure)
        {
            return Result<AssortmentResponse>.Failure(created.Error!);
        }

        var assortment = created.Value!;
        _assortments.Add(assortment);

        await _outbox.AddAsync("Assortment", assortment.Id, nameof(AssortmentListed),
            new AssortmentListed(_tenant.TenantId, assortment.Id,
                assortment.StoreId, assortment.SkuId, assortment.EffectiveFrom,
                DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<AssortmentResponse>.Failure(Errors.Conflict(
                "This SKU is already listed at this store."));
        }

        return Result<AssortmentResponse>.Success(AssortmentResponse.From(assortment));
    }
}
