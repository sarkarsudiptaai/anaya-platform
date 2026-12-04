namespace Anaya.Shared.Kernel;

public sealed record Error(string Code, string Message);

public class Result
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public Error? Error { get; }

    protected Result(bool ok, Error? e)
    {
        IsSuccess = ok;
        Error = e;
    }

    public static Result Success() => new(true, null);
    public static Result Failure(Error e) => new(false, e);
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    /// <summary>
    /// True when the command returned an existing document instead of
    /// creating a new one — the idempotent-replay path. Controllers return
    /// 200 (Ok) for a replay and 201 (CreatedAtAction) for a fresh create;
    /// without this flag the two are indistinguishable and the replay
    /// wrongly returns 201 (found 2026-12-04: the POS and Orders Api tests
    /// asserted 200 while their controllers returned 201 unconditionally).
    /// </summary>
    public bool IsReplay { get; }

    private Result(T v) : base(true, null)
    {
        Value = v;
    }

    private Result(T v, bool isReplay) : base(true, null)
    {
        Value = v;
        IsReplay = isReplay;
    }

    private Result(Error e) : base(false, e)
    {
    }

    public static Result<T> Success(T v) => new(v);

    public static Result<T> SuccessReplay(T v) => new(v, true);

    public static new Result<T> Failure(Error e) => new(e);
}
