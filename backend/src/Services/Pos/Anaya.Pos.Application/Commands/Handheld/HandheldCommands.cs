using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Handheld;

/// <summary>
/// Handheld task inbox + label queue + price check (Slice 7,
/// S-E6.6/S-E6.7/S-E6.8). Actor always from the JWT; store scope enforced
/// in every handler. A task assigned to a device must name an ACTIVE
/// HANDHELD device of that store (Slice 4 provisioning) — work is never
/// assigned to an invented device. Label jobs queue with their payload;
/// PRINTED only on explicit confirmation, reprint is a new linked job.
/// Price check reads the master pack (server price authority, Slice 6)
/// and never starts a sale.
/// </summary>
public sealed record CreateHandheldTaskCommand(
    CreateHandheldTaskRequest Request, PosActor? Actor = null)
    : ICommand<HandheldTaskResponse>;

public sealed class CreateHandheldTaskCommandValidator
    : AbstractValidator<CreateHandheldTaskCommand>
{
    public CreateHandheldTaskCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.TaskType).NotEmpty();
        RuleFor(x => x.Request.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.ExpectedLines).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateHandheldTaskCommandHandler
    : IRequestHandler<CreateHandheldTaskCommand, Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IDeviceRepository? _devices;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public CreateHandheldTaskCommandHandler(IHandheldTaskRepository tasks,
        IUnitOfWork uow, IDeviceRepository? devices = null,
        TimeProvider? clock = null)
    {
        _tasks = tasks; _uow = uow; _devices = devices;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<HandheldTaskResponse>> Handle(
        CreateHandheldTaskCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        if (cmd.Request.DeviceId is { } deviceId && _devices is not null)
        {
            var device = await _devices.GetByIdAsync(deviceId, ct);
            if (device is null || device.DeviceType != EnrolledDevice.Handheld
                || device.Status != EnrolledDevice.Active
                || device.StoreId != cmd.Request.StoreId)
            {
                return Result<HandheldTaskResponse>.Failure(Errors.Validation(
                    "DeviceId must name an ACTIVE enrolled HANDHELD device " +
                    "of this store."));
            }
        }
        var created = HandheldTask.Create(cmd.Request.StoreId,
            cmd.Request.DeviceId, cmd.Request.OperatorId,
            cmd.Request.TaskType, cmd.Request.Title, cmd.Request.Reference,
            cmd.Request.ExpectedLines);
        if (created.IsFailure)
            return Result<HandheldTaskResponse>.Failure(created.Error!);
        _tasks.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(
            HandheldTaskResponse.From(created.Value!));
    }
}

public sealed record ClaimHandheldTaskCommand(Guid TaskId,
    ClaimHandheldTaskRequest Request, PosActor? Actor = null)
    : ICommand<HandheldTaskResponse>;

public sealed class ClaimHandheldTaskCommandValidator
    : AbstractValidator<ClaimHandheldTaskCommand>
{
    public ClaimHandheldTaskCommandValidator() =>
        RuleFor(x => x.TaskId).NotEmpty();
}

public sealed class ClaimHandheldTaskCommandHandler
    : IRequestHandler<ClaimHandheldTaskCommand, Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public ClaimHandheldTaskCommandHandler(IHandheldTaskRepository tasks,
        IUnitOfWork uow, TimeProvider? clock = null)
    {
        _tasks = tasks; _uow = uow; _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<HandheldTaskResponse>> Handle(
        ClaimHandheldTaskCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return Result<HandheldTaskResponse>.Failure(
                Errors.NotFound("HandheldTask"));
        var scope = actor.Value!.RequireStore(task.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        var claimed = task.Claim(actor.Value.UserId, cmd.Request.DeviceId,
            _clock.GetUtcNow());
        if (claimed.IsFailure)
            return Result<HandheldTaskResponse>.Failure(claimed.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(
            HandheldTaskResponse.From(task));
    }
}

public sealed record ReportHandheldProgressCommand(Guid TaskId,
    HandheldProgressRequest Request, PosActor? Actor = null)
    : ICommand<HandheldTaskResponse>;

public sealed class ReportHandheldProgressCommandValidator
    : AbstractValidator<ReportHandheldProgressCommand>
{
    public ReportHandheldProgressCommandValidator()
    {
        RuleFor(x => x.TaskId).NotEmpty();
        RuleFor(x => x.Request.ScannedLines).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.ScannedQty).GreaterThanOrEqualTo(0);
    }
}

public sealed class ReportHandheldProgressCommandHandler
    : IRequestHandler<ReportHandheldProgressCommand,
        Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IUnitOfWork _uow;

    public ReportHandheldProgressCommandHandler(IHandheldTaskRepository tasks,
        IUnitOfWork uow)
    {
        _tasks = tasks; _uow = uow;
    }

    public async Task<Result<HandheldTaskResponse>> Handle(
        ReportHandheldProgressCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return Result<HandheldTaskResponse>.Failure(
                Errors.NotFound("HandheldTask"));
        var scope = actor.Value!.RequireStore(task.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        var reported = task.ReportProgress(cmd.Request.ScannedLines,
            cmd.Request.ScannedQty);
        if (reported.IsFailure)
            return Result<HandheldTaskResponse>.Failure(reported.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(
            HandheldTaskResponse.From(task));
    }
}

public sealed record CompleteHandheldTaskCommand(Guid TaskId,
    CompleteHandheldTaskRequest Request, PosActor? Actor = null)
    : ICommand<HandheldTaskResponse>;

public sealed class CompleteHandheldTaskCommandValidator
    : AbstractValidator<CompleteHandheldTaskCommand>
{
    public CompleteHandheldTaskCommandValidator() =>
        RuleFor(x => x.TaskId).NotEmpty();
}

public sealed class CompleteHandheldTaskCommandHandler
    : IRequestHandler<CompleteHandheldTaskCommand, Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public CompleteHandheldTaskCommandHandler(IHandheldTaskRepository tasks,
        IUnitOfWork uow, TimeProvider? clock = null)
    {
        _tasks = tasks; _uow = uow; _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<HandheldTaskResponse>> Handle(
        CompleteHandheldTaskCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return Result<HandheldTaskResponse>.Failure(
                Errors.NotFound("HandheldTask"));
        var scope = actor.Value!.RequireStore(task.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        var done = task.Complete(actor.Value.UserId, cmd.Request.Note,
            _clock.GetUtcNow());
        if (done.IsFailure)
            return Result<HandheldTaskResponse>.Failure(done.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(
            HandheldTaskResponse.From(task));
    }
}

public sealed record CancelHandheldTaskCommand(Guid TaskId,
    CompleteHandheldTaskRequest Request, PosActor? Actor = null)
    : ICommand<HandheldTaskResponse>;

public sealed class CancelHandheldTaskCommandValidator
    : AbstractValidator<CancelHandheldTaskCommand>
{
    public CancelHandheldTaskCommandValidator() =>
        RuleFor(x => x.TaskId).NotEmpty();
}

public sealed class CancelHandheldTaskCommandHandler
    : IRequestHandler<CancelHandheldTaskCommand, Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IUnitOfWork _uow;

    public CancelHandheldTaskCommandHandler(IHandheldTaskRepository tasks,
        IUnitOfWork uow)
    {
        _tasks = tasks; _uow = uow;
    }

    public async Task<Result<HandheldTaskResponse>> Handle(
        CancelHandheldTaskCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return Result<HandheldTaskResponse>.Failure(
                Errors.NotFound("HandheldTask"));
        var scope = actor.Value!.RequireStore(task.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        var cancelled = task.Cancel(cmd.Request.Note);
        if (cancelled.IsFailure)
            return Result<HandheldTaskResponse>.Failure(cancelled.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(
            HandheldTaskResponse.From(task));
    }
}

// ---------- Label print queue (S-E6.7) ----------

public sealed record QueueLabelPrintJobCommand(
    CreateLabelPrintJobRequest Request, PosActor? Actor = null)
    : ICommand<LabelPrintJobResponse>;

public sealed class QueueLabelPrintJobCommandValidator
    : AbstractValidator<QueueLabelPrintJobCommand>
{
    public QueueLabelPrintJobCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Template).NotEmpty();
        RuleFor(x => x.Request.Payload).NotEmpty();
        RuleFor(x => x.Request.Copies).InclusiveBetween(1, 100);
    }
}

public sealed class QueueLabelPrintJobCommandHandler
    : IRequestHandler<QueueLabelPrintJobCommand, Result<LabelPrintJobResponse>>
{
    private readonly ILabelPrintJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public QueueLabelPrintJobCommandHandler(ILabelPrintJobRepository jobs,
        IUnitOfWork uow)
    {
        _jobs = jobs; _uow = uow;
    }

    public async Task<Result<LabelPrintJobResponse>> Handle(
        QueueLabelPrintJobCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(scope.Error!);
        var created = LabelPrintJob.Create(cmd.Request.StoreId,
            cmd.Request.DeviceId, cmd.Request.Template, cmd.Request.Payload,
            cmd.Request.RenderedPayload, cmd.Request.Copies,
            actor.Value.UserId);
        if (created.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(created.Error!);
        _jobs.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<LabelPrintJobResponse>.Success(
            LabelPrintJobResponse.From(created.Value!));
    }
}

public sealed record MarkLabelPrintedCommand(Guid JobId, PosActor? Actor = null)
    : ICommand<LabelPrintJobResponse>;

public sealed class MarkLabelPrintedCommandValidator
    : AbstractValidator<MarkLabelPrintedCommand>
{
    public MarkLabelPrintedCommandValidator() => RuleFor(x => x.JobId).NotEmpty();
}

public sealed class MarkLabelPrintedCommandHandler
    : IRequestHandler<MarkLabelPrintedCommand, Result<LabelPrintJobResponse>>
{
    private readonly ILabelPrintJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public MarkLabelPrintedCommandHandler(ILabelPrintJobRepository jobs,
        IUnitOfWork uow, TimeProvider? clock = null)
    {
        _jobs = jobs; _uow = uow; _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<LabelPrintJobResponse>> Handle(
        MarkLabelPrintedCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(actor.Error!);
        var job = await _jobs.GetByIdAsync(cmd.JobId, ct);
        if (job is null)
            return Result<LabelPrintJobResponse>.Failure(
                Errors.NotFound("LabelPrintJob"));
        var scope = actor.Value!.RequireStore(job.StoreId);
        if (scope.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(scope.Error!);
        var marked = job.MarkPrinted(_clock.GetUtcNow());
        if (marked.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(marked.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<LabelPrintJobResponse>.Success(
            LabelPrintJobResponse.From(job));
    }
}

public sealed record MarkLabelFailedCommand(Guid JobId,
    FailLabelPrintJobRequest Request, PosActor? Actor = null)
    : ICommand<LabelPrintJobResponse>;

public sealed class MarkLabelFailedCommandValidator
    : AbstractValidator<MarkLabelFailedCommand>
{
    public MarkLabelFailedCommandValidator() => RuleFor(x => x.JobId).NotEmpty();
}

public sealed class MarkLabelFailedCommandHandler
    : IRequestHandler<MarkLabelFailedCommand, Result<LabelPrintJobResponse>>
{
    private readonly ILabelPrintJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public MarkLabelFailedCommandHandler(ILabelPrintJobRepository jobs,
        IUnitOfWork uow)
    {
        _jobs = jobs; _uow = uow;
    }

    public async Task<Result<LabelPrintJobResponse>> Handle(
        MarkLabelFailedCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(actor.Error!);
        var job = await _jobs.GetByIdAsync(cmd.JobId, ct);
        if (job is null)
            return Result<LabelPrintJobResponse>.Failure(
                Errors.NotFound("LabelPrintJob"));
        var scope = actor.Value!.RequireStore(job.StoreId);
        if (scope.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(scope.Error!);
        var marked = job.MarkFailed(cmd.Request.Reason);
        if (marked.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(marked.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<LabelPrintJobResponse>.Success(
            LabelPrintJobResponse.From(job));
    }
}

/// <summary>Reprint: a new QUEUED job linked to the original (S-E6.7) —
/// the original (printed or failed) stays as evidence.</summary>
public sealed record ReprintLabelCommand(Guid JobId, PosActor? Actor = null)
    : ICommand<LabelPrintJobResponse>;

public sealed class ReprintLabelCommandValidator
    : AbstractValidator<ReprintLabelCommand>
{
    public ReprintLabelCommandValidator() => RuleFor(x => x.JobId).NotEmpty();
}

public sealed class ReprintLabelCommandHandler
    : IRequestHandler<ReprintLabelCommand, Result<LabelPrintJobResponse>>
{
    private readonly ILabelPrintJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public ReprintLabelCommandHandler(ILabelPrintJobRepository jobs,
        IUnitOfWork uow)
    {
        _jobs = jobs; _uow = uow;
    }

    public async Task<Result<LabelPrintJobResponse>> Handle(
        ReprintLabelCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(actor.Error!);
        var original = await _jobs.GetByIdAsync(cmd.JobId, ct);
        if (original is null)
            return Result<LabelPrintJobResponse>.Failure(
                Errors.NotFound("LabelPrintJob"));
        var scope = actor.Value!.RequireStore(original.StoreId);
        if (scope.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(scope.Error!);
        var created = LabelPrintJob.Create(original.StoreId, original.DeviceId,
            original.Template, original.Payload, original.RenderedPayload,
            original.Copies, actor.Value.UserId, original.Id);
        if (created.IsFailure)
            return Result<LabelPrintJobResponse>.Failure(created.Error!);
        _jobs.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<LabelPrintJobResponse>.Success(
            LabelPrintJobResponse.From(created.Value!));
    }
}

public sealed record ReleaseHandheldTaskCommand(Guid TaskId,
    CompleteHandheldTaskRequest Request, PosActor? Actor = null,
    bool IsManager = false)
    : ICommand<HandheldTaskResponse>;

public sealed class ReleaseHandheldTaskCommandValidator
    : AbstractValidator<ReleaseHandheldTaskCommand>
{
    public ReleaseHandheldTaskCommandValidator() =>
        RuleFor(x => x.TaskId).NotEmpty();
}

/// <summary>Slice A: CLAIMED → OPEN release (see HandheldTask.Release).</summary>
public sealed class ReleaseHandheldTaskCommandHandler
    : IRequestHandler<ReleaseHandheldTaskCommand, Result<HandheldTaskResponse>>
{
    private readonly IHandheldTaskRepository _tasks;
    private readonly IUnitOfWork _uow;
    public ReleaseHandheldTaskCommandHandler(IHandheldTaskRepository tasks, IUnitOfWork uow)
    { _tasks = tasks; _uow = uow; }

    public async Task<Result<HandheldTaskResponse>> Handle(
        ReleaseHandheldTaskCommand cmd, CancellationToken ct)
    {
        var actor = PosActor.Require(cmd.Actor);
        if (actor.IsFailure)
            return Result<HandheldTaskResponse>.Failure(actor.Error!);
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return Result<HandheldTaskResponse>.Failure(Errors.NotFound("HandheldTask"));
        var scope = actor.Value!.RequireStore(task.StoreId);
        if (scope.IsFailure)
            return Result<HandheldTaskResponse>.Failure(scope.Error!);
        var released = task.Release(actor.Value.UserId, cmd.IsManager, cmd.Request.Note);
        if (released.IsFailure)
            return Result<HandheldTaskResponse>.Failure(released.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<HandheldTaskResponse>.Success(HandheldTaskResponse.From(task));
    }
}
