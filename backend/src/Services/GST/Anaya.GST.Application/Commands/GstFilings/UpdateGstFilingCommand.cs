using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.GstFilings;

/// <summary>
/// Changes the period of a DRAFT filing. A FILED return is a submitted
/// compliance record and is never edited.
/// </summary>
public sealed record UpdateGstFilingCommand(Guid GstFilingId, UpdateGstFilingRequest Request)
    : ICommand<GstFilingResponse>;

public sealed class UpdateGstFilingCommandValidator : AbstractValidator<UpdateGstFilingCommand>
{
    public UpdateGstFilingCommandValidator()
    {
        RuleFor(x => x.GstFilingId).NotEmpty();
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class UpdateGstFilingCommandHandler
    : IRequestHandler<UpdateGstFilingCommand, Result<GstFilingResponse>>
{
    private readonly IGstFilingRepository _filings;
    private readonly IUnitOfWork _uow;

    public UpdateGstFilingCommandHandler(IGstFilingRepository filings, IUnitOfWork uow)
    {
        _filings = filings;
        _uow = uow;
    }

    public async Task<Result<GstFilingResponse>> Handle(UpdateGstFilingCommand cmd,
        CancellationToken ct)
    {
        var filing = await _filings.GetByIdAsync(cmd.GstFilingId, ct);
        if (filing is null)
        {
            return Result<GstFilingResponse>.Failure(Errors.NotFound("GstFiling"));
        }

        var updated = filing.Update(cmd.Request.Period);
        if (updated.IsFailure)
        {
            return Result<GstFilingResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GstFilingResponse>.Success(GstFilingResponse.From(filing));
    }
}
