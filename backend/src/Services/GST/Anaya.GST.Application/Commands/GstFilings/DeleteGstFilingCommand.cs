using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.GstFilings;

/// <summary>
/// Deletes a DRAFT filing. A FILED return is a submitted compliance
/// record and is never deleted — 409.
/// </summary>
public sealed record DeleteGstFilingCommand(Guid GstFilingId) : ICommand;

public sealed class DeleteGstFilingCommandValidator : AbstractValidator<DeleteGstFilingCommand>
{
    public DeleteGstFilingCommandValidator()
    {
        RuleFor(x => x.GstFilingId).NotEmpty();
    }
}

public sealed class DeleteGstFilingCommandHandler
    : IRequestHandler<DeleteGstFilingCommand, Result>
{
    private readonly IGstFilingRepository _filings;
    private readonly IUnitOfWork _uow;

    public DeleteGstFilingCommandHandler(IGstFilingRepository filings, IUnitOfWork uow)
    {
        _filings = filings;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteGstFilingCommand cmd, CancellationToken ct)
    {
        var filing = await _filings.GetByIdAsync(cmd.GstFilingId, ct);
        if (filing is null)
        {
            return Result.Failure(Errors.NotFound("GstFiling"));
        }

        if (filing.Status != Domain.GstFiling.Draft)
        {
            return Result.Failure(Errors.Conflict(
                "Only a DRAFT filing can be deleted."));
        }

        _filings.Remove(filing);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
