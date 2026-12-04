using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.ExceptionCases;

public sealed record GetExceptionCaseByIdQuery(Guid ExceptionCaseId)
    : IQuery<ExceptionCaseResponse>;

public sealed class GetExceptionCaseByIdQueryValidator
    : AbstractValidator<GetExceptionCaseByIdQuery>
{
    public GetExceptionCaseByIdQueryValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
    }
}

public sealed class GetExceptionCaseByIdQueryHandler
    : IRequestHandler<GetExceptionCaseByIdQuery, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;

    public GetExceptionCaseByIdQueryHandler(IExceptionCaseRepository cases)
    {
        _cases = cases;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        GetExceptionCaseByIdQuery query, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(query.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
