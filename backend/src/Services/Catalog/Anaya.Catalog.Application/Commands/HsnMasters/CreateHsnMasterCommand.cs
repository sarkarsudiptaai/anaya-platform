using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.HsnMasters;

/// <summary>Creates an HSN master row. No outbox event (no HSN event exists).</summary>
public sealed record CreateHsnMasterCommand(CreateHsnMasterRequest Request) : ICommand<HsnMasterResponse>;

public sealed class CreateHsnMasterCommandValidator : AbstractValidator<CreateHsnMasterCommand>
{
    public CreateHsnMasterCommandValidator()
    {
        RuleFor(x => x.Request.HsnCode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Description).MaximumLength(500).When(x => x.Request.Description is not null);
        RuleFor(x => x.Request.GstRate).GreaterThanOrEqualTo(0).When(x => x.Request.GstRate.HasValue);
    }
}

public sealed class CreateHsnMasterCommandHandler : IRequestHandler<CreateHsnMasterCommand, Result<HsnMasterResponse>>
{
    private readonly IHsnMasterRepository _hsnMasters;
    private readonly IUnitOfWork _uow;

    public CreateHsnMasterCommandHandler(IHsnMasterRepository hsnMasters, IUnitOfWork uow)
    {
        _hsnMasters = hsnMasters;
        _uow = uow;
    }

    public async Task<Result<HsnMasterResponse>> Handle(CreateHsnMasterCommand cmd, CancellationToken ct)
    {
        var created = Domain.HsnMaster.Create(cmd.Request.HsnCode, cmd.Request.Description, cmd.Request.GstRate);
        if (created.IsFailure)
        {
            return Result<HsnMasterResponse>.Failure(created.Error!);
        }

        // DDL: hsn_code is UNIQUE across all tenants, not per tenant.
        if (await _hsnMasters.ExistsAsync(h => h.HsnCode == cmd.Request.HsnCode, ct))
        {
            return Result<HsnMasterResponse>.Failure(
                Errors.Conflict($"HSN code '{cmd.Request.HsnCode}' already exists."));
        }

        var hsn = created.Value!;
        _hsnMasters.Add(hsn);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<HsnMasterResponse>.Failure(
                Errors.Conflict($"HSN code '{cmd.Request.HsnCode}' already exists."));
        }

        return Result<HsnMasterResponse>.Success(HsnMasterResponse.From(hsn));
    }
}
