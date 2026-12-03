namespace SmartHire.Application.Common;

public abstract record Result<T>
{
    private Result() { }

    public sealed record Success(T Value) : Result<T>;

    public sealed record Failure(string Code) : Result<T>;
}
