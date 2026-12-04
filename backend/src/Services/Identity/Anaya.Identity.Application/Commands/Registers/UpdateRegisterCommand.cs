using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Registers;

/// <summary>Renames a register / changes its opening cash. The register code never changes.</summary>
public sealed record UpdateRegisterCommand(Guid RegisterId, string Name, decimal OpeningCash)
    : ICommand<RegisterDto>;

public sealed class UpdateRegisterCommandValidator : AbstractValidator<UpdateRegisterCommand>
{
    public UpdateRegisterCommandValidator()
    {
        RuleFor(x => x.RegisterId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.OpeningCash).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateRegisterCommandHandler : IRequestHandler<UpdateRegisterCommand, Result<RegisterDto>>
{
    private readonly IRepository<Register> _registers;
    private readonly IUnitOfWork _uow;

    public UpdateRegisterCommandHandler(IRepository<Register> registers, IUnitOfWork uow)
    {
        _registers = registers;
        _uow = uow;
    }

    public async Task<Result<RegisterDto>> Handle(UpdateRegisterCommand cmd, CancellationToken ct)
    {
        var register = await _registers.GetByIdAsync(cmd.RegisterId, ct);
        if (register is null)
        {
            return Result<RegisterDto>.Failure(Errors.NotFound($"Register {cmd.RegisterId}"));
        }

        var updated = register.Update(cmd.Name, cmd.OpeningCash);
        if (updated.IsFailure)
        {
            return Result<RegisterDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<RegisterDto>.Success(RegisterDto.From(register));
    }
}
