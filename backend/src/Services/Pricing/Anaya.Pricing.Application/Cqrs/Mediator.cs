using System.Reflection;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pricing.Application.Cqrs;

/// <summary>A command that returns a value.</summary>
public interface ICommand<TResponse> : IRequest<Result<TResponse>>
{
}

/// <summary>A command that returns only success/failure.</summary>
public interface ICommand : IRequest<Result>
{
}

/// <summary>A read-only query that returns a value.</summary>
public interface IQuery<TResponse> : IRequest<Result<TResponse>>
{
}

/// <summary>
/// Runs every <c>IValidator&lt;TRequest&gt;</c> before the handler, for every
/// command/query, with no per-handler code. On failure it returns WITHOUT calling
/// the handler: <c>Result.Failure(Errors.Validation(...))</c> when the response
/// is <c>Result</c>, <c>Result&lt;T&gt;.Failure(...)</c> when it is
/// <c>Result&lt;T&gt;</c> (built via the generic type). A
/// <c>ValidationException</c> is thrown only for a non-Result response, which
/// cannot occur — every command/query returns a Result.
/// This is the same pipeline Identity uses: validation before logic, enforced
/// once, not repeated in every handler.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;

    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators)
    {
        _validators = validators;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        if (_validators.Any())
        {
            var context = new ValidationContext<TRequest>(request);
            var results = await Task.WhenAll(_validators.Select(v => v.ValidateAsync(context, ct)));
            var failures = results.SelectMany(r => r.Errors).Where(f => f is not null).ToList();
            if (failures.Count > 0)
            {
                var error = Errors.Validation(string.Join("; ", failures.Select(f => f.ErrorMessage)));
                var responseType = typeof(TResponse);

                if (responseType == typeof(Result))
                {
                    return (TResponse)(object)Result.Failure(error);
                }

                if (responseType.IsGenericType
                    && responseType.GetGenericTypeDefinition() == typeof(Result<>))
                {
                    var failure = responseType
                        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                        .Single(m => m.Name == "Failure"
                            && m.GetParameters() is [{ ParameterType: var p }] && p == typeof(Error));
                    return (TResponse)failure.Invoke(null, new object[] { error })!;
                }

                throw new ValidationException(failures);
            }
        }

        return await next();
    }
}
