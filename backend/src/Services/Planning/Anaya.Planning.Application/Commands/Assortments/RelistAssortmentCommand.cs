using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Assortments;

/// <summary>
/// Puts a SKU back on a store's list (DELISTED → LISTED). Emits
/// <c>AssortmentListed</c> — the SKU is listed at the store again.
/// </summary>
public sealed record RelistAssortmentCommand(Guid AssortmentId)
    : ICommand<AssortmentResponse>;

public sealed class RelistAssortmentCommandValidator : AbstractValidator<RelistAssortmentCommand>
{
    public RelistAssortmentCommandValidator()
    {
        RuleFor(x => x.AssortmentId).NotEmpty();
    }
}

public sealed class RelistAssortmentCommandHandler
    : IRequestHandler<RelistAssortmentCommand, Result<AssortmentResponse>>
{
    private readonly IAssortmentRepository _assortments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RelistAssortmentCommandHandler(IAssortmentRepository assortments,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _assortments = assortments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AssortmentResponse>> Handle(RelistAssortmentCommand cmd,
        CancellationToken ct)
    {
        var assortment = await _assortments.GetByIdAsync(cmd.AssortmentId, ct);
        if (assortment is null)
        {
            return Result<AssortmentResponse>.Failure(Errors.NotFound("Assortment"));
        }

        var relisted = assortment.Relist();
        if (relisted.IsFailure)
        {
            return Result<AssortmentResponse>.Failure(relisted.Error!);
        }

        await _outbox.AddAsync("Assortment", assortment.Id, nameof(AssortmentListed),
            new AssortmentListed(_tenant.TenantId, assortment.Id,
                assortment.StoreId, assortment.SkuId, assortment.EffectiveFrom,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AssortmentResponse>.Success(AssortmentResponse.From(assortment));
    }
}
