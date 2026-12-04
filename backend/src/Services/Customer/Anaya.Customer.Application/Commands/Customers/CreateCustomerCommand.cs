using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Creates an ACTIVE customer. Code is unique per tenant — a duplicate
/// returns 409. The customer master is structure only until Phase 5 (M01
/// Option B): D-3, the customer identity key, is deferred, so a missing
/// IdentityKeyType defaults to PHONE and no identity-key scheme is invented
/// here. Emits <c>CustomerCreated</c>. No loyalty account is created with
/// the customer — enrolment is an explicit call (EnrollLoyaltyAccount), so
/// a customer can exist without being in the programme.
/// </summary>
public sealed record CreateCustomerCommand(CreateCustomerRequest Request)
    : ICommand<CustomerResponse>;

public sealed class CreateCustomerCommandValidator : AbstractValidator<CreateCustomerCommand>
{
    public CreateCustomerCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Phone).MaximumLength(32)
            .When(x => x.Request.Phone is not null);
        RuleFor(x => x.Request.Email).EmailAddress().MaximumLength(200)
            .When(x => x.Request.Email is not null);
        RuleFor(x => x.Request.IdentityKeyType).MaximumLength(32)
            .When(x => x.Request.IdentityKeyType is not null);
    }
}

public sealed class CreateCustomerCommandHandler
    : IRequestHandler<CreateCustomerCommand, Result<CustomerResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CustomerResponse>> Handle(CreateCustomerCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _customers.ExistsAsync(c => c.Code == request.Code, ct))
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer {request.Code} already exists."));
        }

        var created = Domain.Customer.Create(request.Code, request.FullName, request.Phone,
            request.Email, request.IdentityKeyType);
        if (created.IsFailure)
        {
            return Result<CustomerResponse>.Failure(created.Error!);
        }

        var customer = created.Value!;
        _customers.Add(customer);

        await _outbox.AddAsync("Customer", customer.Id, nameof(CustomerCreated),
            new CustomerCreated(_tenant.TenantId, customer.Id, customer.Code,
                customer.FullName, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer {request.Code} already exists."));
        }

        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
