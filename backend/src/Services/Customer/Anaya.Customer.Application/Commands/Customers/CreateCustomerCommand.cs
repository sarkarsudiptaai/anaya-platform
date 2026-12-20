using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Creates an ACTIVE customer. Slice 10 Part A — D-3 FROZEN by Babi
/// (2026-12-20): PHONE-FIRST identity. The normalised mobile is required,
/// validated fail-closed, and unique per tenant: a duplicate phone (or
/// code) returns 409 carrying the existing customer id, so the till can
/// attach the existing customer instead of creating a second row. Emits
/// <c>CustomerCreated</c> with the phone (internal bus only). No loyalty
/// account is created here — enrolment is explicit, or automatic on first
/// earn.
/// </summary>
public sealed record CreateCustomerCommand(CreateCustomerRequest Request)
    : ICommand<CustomerResponse>;

public sealed class CreateCustomerCommandValidator : AbstractValidator<CreateCustomerCommand>
{
    public CreateCustomerCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Phone).NotEmpty().MaximumLength(32);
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
    private readonly CustomerIdentityOptions _identity;

    public CreateCustomerCommandHandler(ICustomerRepository customers, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant, CustomerIdentityOptions identity)
    {
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _identity = identity;
    }

    public async Task<Result<CustomerResponse>> Handle(CreateCustomerCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var normalised = Domain.PhoneNumber.Normalize(request.Phone,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Result<CustomerResponse>.Failure(normalised.Error!);
        }

        var byPhone = await _customers.GetByPhoneAsync(normalised.Value!, ct);
        if (byPhone is not null)
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer with phone {Domain.PhoneNumber.Mask(normalised.Value)} " +
                $"already exists: {byPhone.Id}."));
        }

        var byCode = await _customers.GetByCodeAsync(request.Code, ct);
        if (byCode is not null)
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer {request.Code} already exists: {byCode.Id}."));
        }

        var created = Domain.Customer.Create(request.Code, request.FullName, request.Phone,
            request.Email, request.IdentityKeyType,
            _identity.DefaultCountryCode, _identity.NationalNumberLength);
        if (created.IsFailure)
        {
            return Result<CustomerResponse>.Failure(created.Error!);
        }

        var customer = created.Value!;
        if (request.MarketingConsent)
        {
            customer.SetConsent(true, request.ConsentSource ?? "CREATE", null, null);
        }

        _customers.Add(customer);

        await _outbox.AddAsync("Customer", customer.Id, nameof(CustomerCreated),
            new CustomerCreated(_tenant.TenantId, customer.Id, customer.Code,
                customer.FullName, DateTimeOffset.UtcNow, customer.Phone,
                customer.MarketingConsent), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CustomerResponse>.Failure(Errors.Conflict(
                $"Customer {request.Code} / phone " +
                $"{Domain.PhoneNumber.Mask(normalised.Value)} already exists."));
        }

        return Result<CustomerResponse>.Success(CustomerResponse.From(customer));
    }
}
