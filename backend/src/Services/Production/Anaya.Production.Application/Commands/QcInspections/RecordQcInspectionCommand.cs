using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.QcInspections;

/// <summary>
/// Records a quality-check result against a work order, goods receipt or other
/// document. The reference is a plain (type, id) pair — no existence check is
/// possible for documents this service does not own. A production receipt
/// requires a PASS inspection with reference type WORK_ORDER.
/// </summary>
public sealed record RecordQcInspectionCommand(RecordQcInspectionRequest Request) : ICommand<QcInspectionResponse>;

public sealed class RecordQcInspectionCommandValidator : AbstractValidator<RecordQcInspectionCommand>
{
    public RecordQcInspectionCommandValidator()
    {
        RuleFor(x => x.Request.ReferenceType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.ReferenceId).NotEmpty();
        RuleFor(x => x.Request.Result).Must(r => r is Domain.QcInspection.Pass
                or Domain.QcInspection.Fail or Domain.QcInspection.Hold)
            .WithMessage("Result must be PASS, FAIL or HOLD.");
        RuleFor(x => x.Request.Remarks).MaximumLength(1000)
            .When(x => x.Request.Remarks is not null);
    }
}

public sealed class RecordQcInspectionCommandHandler : IRequestHandler<RecordQcInspectionCommand, Result<QcInspectionResponse>>
{
    private readonly IQcInspectionRepository _inspections;
    private readonly IUnitOfWork _uow;

    public RecordQcInspectionCommandHandler(IQcInspectionRepository inspections, IUnitOfWork uow)
    {
        _inspections = inspections;
        _uow = uow;
    }

    public async Task<Result<QcInspectionResponse>> Handle(RecordQcInspectionCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.QcInspection.Create(request.ReferenceType, request.ReferenceId,
            request.Inspector, request.Result, request.Remarks);
        if (created.IsFailure)
        {
            return Result<QcInspectionResponse>.Failure(created.Error!);
        }

        var inspection = created.Value!;
        _inspections.Add(inspection);
        await _uow.SaveChangesAsync(ct);
        return Result<QcInspectionResponse>.Success(QcInspectionResponse.From(inspection));
    }
}
