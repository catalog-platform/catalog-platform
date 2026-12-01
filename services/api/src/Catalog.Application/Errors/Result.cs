namespace Catalog.Application.Errors;

public class Result
{
    protected Result(AppError? error) => Error = error;

    public AppError? Error { get; }

    public bool IsSuccess => Error is null;

    public static Result Ok() => new(null);

    public static Result Fail(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T? value, AppError? error) : base(error) => _value = value;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Result de falha não possui valor.");

    public static Result<T> Ok(T value) => new(value, null);

    public static new Result<T> Fail(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(default, error);
    }
}
