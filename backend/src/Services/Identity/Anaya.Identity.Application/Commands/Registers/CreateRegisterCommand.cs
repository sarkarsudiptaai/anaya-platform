using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Registers;

/// <summary>Creates a till/register inside a store. Code is unique per store.</summary>
public sealed record CreateRegisterCommand(Guid StoreId, string Code, string Name, decimal OpeningCash)
    : ICommand<RegisterDto>;

public sealed class CreateRegisterCommandValidator : AbstractValidator<CreateRegisterCommand>
{
    public CreateRegisterCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.OpeningCash).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateRegisterCommandHandler : IRequestHandler<CreateRegisterCommand, Result<RegisterDto>>
{
    private readonly IRepository<Store> _stores;
    private readonly IRepository<Register> _registers;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public CreateRegisterCommandHandler(
        IRepository<Store> stores,
        IRepository<Register> registers,
        IUnitOfWork uow,
        ITenantProvider tenant)
    {
        _stores = stores;
        _registers = registers;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<RegisterDto>> Handle(CreateRegisterCommand cmd, CancellationToken ct)
    {
        if (await _stores.GetByIdAsync(cmd.StoreId, ct) is null)
        {
            return Result<RegisterDto>.Failure(Errors.NotFound($"Store {cmd.StoreId}"));
        }

        if (await _registers.ExistsAsync(r => r.StoreId == cmd.StoreId && r.Code == cmd.Code, ct))
        {
            return Result<RegisterDto>.Failure(
                Errors.Conflict($"Register code '{cmd.Code}' already exists in this store."));
        }

        var created = Register.Create(_tenant.TenantId, cmd.StoreId, cmd.Code, cmd.Name, cmd.OpeningCash);
        if (created.IsFailure)
        {
            return Result<RegisterDto>.Failure(created.Error!);
        }

        var register = created.Value!;
        _registers.Add(register);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<RegisterDto>.Failure(
                Errors.Conflict($"Register code '{cmd.Code}' already exists in this store."));
        }

        return Result<RegisterDto>.Success(RegisterDto.From(register));
    }
}
