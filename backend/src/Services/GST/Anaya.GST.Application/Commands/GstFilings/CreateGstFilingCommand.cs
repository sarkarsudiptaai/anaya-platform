using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Commands.GstFilings;

/// <summary>
/// Creates a DRAFT GST filing. One filing per (return type, period) per
/// tenant — a duplicate returns 409. Emits <c>GstFilingCreated</c>.
/// </summary>
public sealed record CreateGstFilingCommand(CreateGstFilingRequest Request)
    : ICommand<GstFilingResponse>;

public sealed class CreateGstFilingCommandValidator : AbstractValidator<CreateGstFilingCommand>
{
    public CreateGstFilingCommandValidator()
    {
        RuleFor(x => x.Request.ReturnType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class CreateGstFilingCommandHandler
    : IRequestHandler<CreateGstFilingCommand, Result<GstFilingResponse>>
{
    private readonly IGstFilingRepository _filings;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateGstFilingCommandHandler(IGstFilingRepository filings, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _filings = filings;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<GstFilingResponse>> Handle(CreateGstFilingCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _filings.ExistsAsync(f => f.ReturnType == request.ReturnType
            && f.Period == request.Period, ct))
        {
            return Result<GstFilingResponse>.Failure(Errors.Conflict(
                $"GST filing {request.ReturnType} for {request.Period} already exists."));
        }

        var created = Domain.GstFiling.Create(request.ReturnType, request.Period);
        if (created.IsFailure)
        {
            return Result<GstFilingResponse>.Failure(created.Error!);
        }

        var filing = created.Value!;
        _filings.Add(filing);

        await _outbox.AddAsync("GstFiling", filing.Id, nameof(GstFilingCreated),
            new GstFilingCreated(_tenant.TenantId, filing.Id, filing.ReturnType,
                filing.Period, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<GstFilingResponse>.Failure(Errors.Conflict(
                $"GST filing {request.ReturnType} for {request.Period} already exists."));
        }

        return Result<GstFilingResponse>.Success(GstFilingResponse.From(filing));
    }
}
