using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application.Commands.ReasonCodes;

/// <summary>
/// Creates a reason code. Code is unique per tenant (duplicate → 409); the
/// category must be one of RETURN, ADJUSTMENT, SCRAP, DAMAGE. Reason codes
/// carry no outbox event.
/// </summary>
public sealed record CreateReasonCodeCommand(CreateReasonCodeRequest Request)
    : ICommand<ReasonCodeResponse>;

public sealed class CreateReasonCodeCommandValidator : AbstractValidator<CreateReasonCodeCommand>
{
    public CreateReasonCodeCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Request.Category).Must(c => c is Domain.ReasonCode.Return
                or Domain.ReasonCode.Adjustment or Domain.ReasonCode.Scrap
                or Domain.ReasonCode.Damage)
            .WithMessage("Category must be RETURN, ADJUSTMENT, SCRAP or DAMAGE.");
    }
}

public sealed class CreateReasonCodeCommandHandler : IRequestHandler<CreateReasonCodeCommand, Result<ReasonCodeResponse>>
{
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly IUnitOfWork _uow;

    public CreateReasonCodeCommandHandler(IReasonCodeRepository reasonCodes, IUnitOfWork uow)
    {
        _reasonCodes = reasonCodes;
        _uow = uow;
    }

    public async Task<Result<ReasonCodeResponse>> Handle(CreateReasonCodeCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _reasonCodes.ExistsAsync(r => r.Code == request.Code, ct))
        {
            return Result<ReasonCodeResponse>.Failure(Errors.Conflict(
                $"Reason code {request.Code} already exists."));
        }

        var created = Domain.ReasonCode.Create(request.Code, request.Category, request.Description);
        if (created.IsFailure)
        {
            return Result<ReasonCodeResponse>.Failure(created.Error!);
        }

        _reasonCodes.Add(created.Value!);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ReasonCodeResponse>.Failure(Errors.Conflict(
                $"Reason code {request.Code} already exists."));
        }

        return Result<ReasonCodeResponse>.Success(ReasonCodeResponse.From(created.Value!));
    }
}
