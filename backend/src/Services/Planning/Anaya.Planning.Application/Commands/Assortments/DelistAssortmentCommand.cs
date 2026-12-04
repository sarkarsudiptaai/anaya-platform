using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Assortments;

/// <summary>
/// Takes a SKU off a store's list (LISTED → DELISTED). Delisting is a
/// status change, not a delete. Emits <c>AssortmentDelisted</c>.
/// </summary>
public sealed record DelistAssortmentCommand(Guid AssortmentId)
    : ICommand<AssortmentResponse>;

public sealed class DelistAssortmentCommandValidator : AbstractValidator<DelistAssortmentCommand>
{
    public DelistAssortmentCommandValidator()
    {
        RuleFor(x => x.AssortmentId).NotEmpty();
    }
}

public sealed class DelistAssortmentCommandHandler
    : IRequestHandler<DelistAssortmentCommand, Result<AssortmentResponse>>
{
    private readonly IAssortmentRepository _assortments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DelistAssortmentCommandHandler(IAssortmentRepository assortments,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _assortments = assortments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AssortmentResponse>> Handle(DelistAssortmentCommand cmd,
        CancellationToken ct)
    {
        var assortment = await _assortments.GetByIdAsync(cmd.AssortmentId, ct);
        if (assortment is null)
        {
            return Result<AssortmentResponse>.Failure(Errors.NotFound("Assortment"));
        }

        var delisted = assortment.Delist();
        if (delisted.IsFailure)
        {
            return Result<AssortmentResponse>.Failure(delisted.Error!);
        }

        await _outbox.AddAsync("Assortment", assortment.Id,
            nameof(AssortmentDelisted),
            new AssortmentDelisted(_tenant.TenantId, assortment.Id,
                assortment.StoreId, assortment.SkuId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AssortmentResponse>.Success(AssortmentResponse.From(assortment));
    }
}
