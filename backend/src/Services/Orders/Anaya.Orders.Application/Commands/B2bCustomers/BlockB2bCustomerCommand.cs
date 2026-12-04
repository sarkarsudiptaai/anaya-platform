using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.B2bCustomers;

/// <summary>
/// Blocks a B2B customer (ACTIVE → BLOCKED). A blocked customer fails the
/// credit gate: no new order of theirs can be confirmed until they are
/// unblocked and a fresh credit check approves it. This is the
/// B2B-7001 shape from the retail flow.
/// </summary>
public sealed record BlockB2bCustomerCommand(Guid B2bCustomerId)
    : ICommand<B2bCustomerResponse>;

public sealed class BlockB2bCustomerCommandValidator
    : AbstractValidator<BlockB2bCustomerCommand>
{
    public BlockB2bCustomerCommandValidator()
    {
        RuleFor(x => x.B2bCustomerId).NotEmpty();
    }
}

public sealed class BlockB2bCustomerCommandHandler
    : IRequestHandler<BlockB2bCustomerCommand, Result<B2bCustomerResponse>>
{
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public BlockB2bCustomerCommandHandler(IB2bCustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<B2bCustomerResponse>> Handle(BlockB2bCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.B2bCustomerId, ct);
        if (customer is null)
        {
            return Result<B2bCustomerResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        var blocked = customer.Block();
        if (blocked.IsFailure)
        {
            return Result<B2bCustomerResponse>.Failure(blocked.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<B2bCustomerResponse>.Success(B2bCustomerResponse.From(customer));
    }
}
