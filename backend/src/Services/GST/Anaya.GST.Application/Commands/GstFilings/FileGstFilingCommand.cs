using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.GstFilings;

/// <summary>
/// Submits a DRAFT filing (DRAFT → FILED, FiledAt stamped). The figures
/// are as filed — this service does not recompute the return. Emits
/// <c>GstFilingSubmitted</c>.
/// </summary>
public sealed record FileGstFilingCommand(Guid GstFilingId)
    : ICommand<GstFilingResponse>;

public sealed class FileGstFilingCommandValidator : AbstractValidator<FileGstFilingCommand>
{
    public FileGstFilingCommandValidator()
    {
        RuleFor(x => x.GstFilingId).NotEmpty();
    }
}

public sealed class FileGstFilingCommandHandler
    : IRequestHandler<FileGstFilingCommand, Result<GstFilingResponse>>
{
    private readonly IGstFilingRepository _filings;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public FileGstFilingCommandHandler(IGstFilingRepository filings, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _filings = filings;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<GstFilingResponse>> Handle(FileGstFilingCommand cmd,
        CancellationToken ct)
    {
        var filing = await _filings.GetByIdAsync(cmd.GstFilingId, ct);
        if (filing is null)
        {
            return Result<GstFilingResponse>.Failure(Errors.NotFound("GstFiling"));
        }

        var filed = filing.File();
        if (filed.IsFailure)
        {
            return Result<GstFilingResponse>.Failure(filed.Error!);
        }

        await _outbox.AddAsync("GstFiling", filing.Id, nameof(GstFilingSubmitted),
            new GstFilingSubmitted(_tenant.TenantId, filing.Id, filing.ReturnType,
                filing.Period, filing.FiledAt!.Value, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<GstFilingResponse>.Success(GstFilingResponse.From(filing));
    }
}
