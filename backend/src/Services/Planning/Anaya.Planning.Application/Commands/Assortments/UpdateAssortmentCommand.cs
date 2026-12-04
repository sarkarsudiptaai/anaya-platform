using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Assortments;

/// <summary>
/// Changes the date a listing takes effect from. The status is changed
/// only through Delist/Relist.
/// </summary>
public sealed record UpdateAssortmentCommand(Guid AssortmentId, UpdateAssortmentRequest Request)
    : ICommand<AssortmentResponse>;

public sealed class UpdateAssortmentCommandValidator : AbstractValidator<UpdateAssortmentCommand>
{
    public UpdateAssortmentCommandValidator()
    {
        RuleFor(x => x.AssortmentId).NotEmpty();
    }
}

public sealed class UpdateAssortmentCommandHandler
    : IRequestHandler<UpdateAssortmentCommand, Result<AssortmentResponse>>
{
    private readonly IAssortmentRepository _assortments;
    private readonly IUnitOfWork _uow;

    public UpdateAssortmentCommandHandler(IAssortmentRepository assortments,
        IUnitOfWork uow)
    {
        _assortments = assortments;
        _uow = uow;
    }

    public async Task<Result<AssortmentResponse>> Handle(UpdateAssortmentCommand cmd,
        CancellationToken ct)
    {
        var assortment = await _assortments.GetByIdAsync(cmd.AssortmentId, ct);
        if (assortment is null)
        {
            return Result<AssortmentResponse>.Failure(Errors.NotFound("Assortment"));
        }

        var updated = assortment.UpdateEffectiveFrom(cmd.Request.EffectiveFrom);
        if (updated.IsFailure)
        {
            return Result<AssortmentResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<AssortmentResponse>.Success(AssortmentResponse.From(assortment));
    }
}
