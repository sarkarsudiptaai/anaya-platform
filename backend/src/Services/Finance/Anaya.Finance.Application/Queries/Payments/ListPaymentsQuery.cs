using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Payments;

/// <summary>
/// Paged payment list, filterable by the payable or receivable it applies to.
/// </summary>
public sealed record ListPaymentsQuery(PaginationParams Paging, Guid? PayableId,
    Guid? ReceivableId) : IQuery<PagedResult<PaymentResponse>>;

public sealed class ListPaymentsQueryValidator : AbstractValidator<ListPaymentsQuery>
{
    public ListPaymentsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.PayableId).NotEmpty().When(x => x.PayableId.HasValue);
        RuleFor(x => x.ReceivableId).NotEmpty().When(x => x.ReceivableId.HasValue);
    }
}

public sealed class ListPaymentsQueryHandler
    : IRequestHandler<ListPaymentsQuery, Result<PagedResult<PaymentResponse>>>
{
    private readonly IPaymentRepository _payments;

    public ListPaymentsQueryHandler(IPaymentRepository payments)
    {
        _payments = payments;
    }

    public async Task<Result<PagedResult<PaymentResponse>>> Handle(ListPaymentsQuery query,
        CancellationToken ct)
    {
        var page = await _payments.ListAsync(p =>
            (query.PayableId == null || p.PayableId == query.PayableId)
            && (query.ReceivableId == null || p.ReceivableId == query.ReceivableId),
            query.Paging, ct);
        return Result<PagedResult<PaymentResponse>>.Success(
            new PagedResult<PaymentResponse>(
                page.Items.Select(PaymentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
