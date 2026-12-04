using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.B2bCustomers;

/// <summary>
/// Updates a B2B customer's legal name, GSTIN, credit limit and payment
/// terms. The code is the customer's identity and never changes. The credit
/// limit cannot be lowered below the credit already used.
/// </summary>
public sealed record UpdateB2bCustomerCommand(Guid B2bCustomerId,
    UpdateB2bCustomerRequest Request) : ICommand<B2bCustomerResponse>;

public sealed class UpdateB2bCustomerCommandValidator
    : AbstractValidator<UpdateB2bCustomerCommand>
{
    public UpdateB2bCustomerCommandValidator()
    {
        RuleFor(x => x.B2bCustomerId).NotEmpty();
        RuleFor(x => x.Request.LegalName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Gstin).MaximumLength(15)
            .When(x => x.Request.Gstin is not null);
        RuleFor(x => x.Request.CreditLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.PaymentTerms).MaximumLength(200)
            .When(x => x.Request.PaymentTerms is not null);
    }
}

public sealed class UpdateB2bCustomerCommandHandler
    : IRequestHandler<UpdateB2bCustomerCommand, Result<B2bCustomerResponse>>
{
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public UpdateB2bCustomerCommandHandler(IB2bCustomerRepository customers, IUnitOfWork uow)
    {
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<B2bCustomerResponse>> Handle(UpdateB2bCustomerCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.B2bCustomerId, ct);
        if (customer is null)
        {
            return Result<B2bCustomerResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        var updated = customer.Update(cmd.Request.LegalName, cmd.Request.Gstin,
            cmd.Request.CreditLimit, cmd.Request.PaymentTerms);
        if (updated.IsFailure)
        {
            return Result<B2bCustomerResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<B2bCustomerResponse>.Success(B2bCustomerResponse.From(customer));
    }
}
