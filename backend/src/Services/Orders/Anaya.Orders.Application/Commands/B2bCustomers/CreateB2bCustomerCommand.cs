using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application.Commands.B2bCustomers;

/// <summary>
/// Creates a B2B customer. Code is unique per tenant — a duplicate returns
/// 409. The customer starts ACTIVE with no credit used. Emits
/// <c>B2bCustomerCreated</c>: a new wholesale buyer is meaningful to Finance
/// and to the Customer service.
/// </summary>
public sealed record CreateB2bCustomerCommand(CreateB2bCustomerRequest Request)
    : ICommand<B2bCustomerResponse>;

public sealed class CreateB2bCustomerCommandValidator
    : AbstractValidator<CreateB2bCustomerCommand>
{
    public CreateB2bCustomerCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.LegalName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Gstin).MaximumLength(15)
            .When(x => x.Request.Gstin is not null);
        RuleFor(x => x.Request.CreditLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.PaymentTerms).MaximumLength(200)
            .When(x => x.Request.PaymentTerms is not null);
    }
}

public sealed class CreateB2bCustomerCommandHandler
    : IRequestHandler<CreateB2bCustomerCommand, Result<B2bCustomerResponse>>
{
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateB2bCustomerCommandHandler(IB2bCustomerRepository customers, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<B2bCustomerResponse>> Handle(CreateB2bCustomerCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _customers.ExistsAsync(c => c.Code == request.Code, ct))
        {
            return Result<B2bCustomerResponse>.Failure(Errors.Conflict(
                $"B2B customer {request.Code} already exists."));
        }

        var created = Domain.B2bCustomer.Create(request.Code, request.LegalName,
            request.Gstin, request.CreditLimit, request.PaymentTerms);
        if (created.IsFailure)
        {
            return Result<B2bCustomerResponse>.Failure(created.Error!);
        }

        var customer = created.Value!;
        _customers.Add(customer);

        await _outbox.AddAsync("B2bCustomer", customer.Id, nameof(B2bCustomerCreated),
            new B2bCustomerCreated(_tenant.TenantId, customer.Id, customer.LegalName,
                customer.CreditLimit, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<B2bCustomerResponse>.Failure(Errors.Conflict(
                $"B2B customer {request.Code} already exists."));
        }

        return Result<B2bCustomerResponse>.Success(B2bCustomerResponse.From(customer));
    }
}
