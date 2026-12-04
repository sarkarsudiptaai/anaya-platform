using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.ReasonCodes;

/// <summary>
/// Updates a reason code's description. Code and category are immutable after
/// creation — adjustments and quarantine records store the code as text.
/// </summary>
public sealed record UpdateReasonCodeCommand(Guid ReasonCodeId, UpdateReasonCodeRequest Request)
    : ICommand<ReasonCodeResponse>;

public sealed class UpdateReasonCodeCommandValidator : AbstractValidator<UpdateReasonCodeCommand>
{
    public UpdateReasonCodeCommandValidator()
    {
        RuleFor(x => x.ReasonCodeId).NotEmpty();
    }
}

public sealed class UpdateReasonCodeCommandHandler : IRequestHandler<UpdateReasonCodeCommand, Result<ReasonCodeResponse>>
{
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly IUnitOfWork _uow;

    public UpdateReasonCodeCommandHandler(IReasonCodeRepository reasonCodes, IUnitOfWork uow)
    {
        _reasonCodes = reasonCodes;
        _uow = uow;
    }

    public async Task<Result<ReasonCodeResponse>> Handle(UpdateReasonCodeCommand cmd, CancellationToken ct)
    {
        var reasonCode = await _reasonCodes.GetByIdAsync(cmd.ReasonCodeId, ct);
        if (reasonCode is null)
        {
            return Result<ReasonCodeResponse>.Failure(Errors.NotFound("ReasonCode"));
        }

        var updated = reasonCode.UpdateDescription(cmd.Request.Description);
        if (updated.IsFailure)
        {
            return Result<ReasonCodeResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ReasonCodeResponse>.Success(ReasonCodeResponse.From(reasonCode));
    }
}
