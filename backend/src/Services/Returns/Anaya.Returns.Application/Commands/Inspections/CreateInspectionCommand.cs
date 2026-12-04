using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Inspections;

/// <summary>
/// Records an inspection decision on a return: RESTOCK, REFURBISH or DISPOSE.
/// The return must be UNDER_INSPECTION — nothing is inspected before the
/// return is received and moved to inspection, and nothing is inspected after
/// the return has taken its outcome. A REFURBISH decision sends the goods for
/// refurbishment and does not by itself move the return; the goods come back
/// and are inspected again before the outcome is recorded. Emits
/// <c>ReturnInspected</c> with the decision.
/// </summary>
public sealed record CreateInspectionCommand(Guid ReturnId, CreateInspectionRequest Request)
    : ICommand<InspectionResponse>;

public sealed class CreateInspectionCommandValidator
    : AbstractValidator<CreateInspectionCommand>
{
    public CreateInspectionCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Request.Inspector).NotEmpty();
        RuleFor(x => x.Request.Result).Must(r => r is Domain.Inspection.Restock
                or Domain.Inspection.Refurbish or Domain.Inspection.Dispose)
            .WithMessage("Result must be RESTOCK, REFURBISH or DISPOSE.");
        RuleFor(x => x.Request.Remarks).MaximumLength(1000)
            .When(x => x.Request.Remarks is not null);
    }
}

public sealed class CreateInspectionCommandHandler
    : IRequestHandler<CreateInspectionCommand, Result<InspectionResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IInspectionRepository _inspections;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateInspectionCommandHandler(IReturnRepository returns,
        IInspectionRepository inspections, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _returns = returns;
        _inspections = inspections;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<InspectionResponse>> Handle(CreateInspectionCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<InspectionResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<InspectionResponse>.Failure(Errors.Validation(
                $"Inspections can only be recorded while the return is UNDER_INSPECTION " +
                $"(current status: {ret.Status})."));
        }

        var created = Domain.Inspection.Create(cmd.ReturnId, cmd.Request.Inspector,
            cmd.Request.Result, cmd.Request.Remarks);
        if (created.IsFailure)
        {
            return Result<InspectionResponse>.Failure(created.Error!);
        }

        var inspection = created.Value!;
        _inspections.Add(inspection);

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnInspected),
            new ReturnInspected(_tenant.TenantId, ret.Id, inspection.Id,
                inspection.Inspector, inspection.Result, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<InspectionResponse>.Success(InspectionResponse.From(inspection));
    }
}
