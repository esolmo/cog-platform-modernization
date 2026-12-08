namespace Cog.Domain.Common;

/// <summary>The outcome of an operation that produces a value: the value, or why it failed.</summary>
public class Result<T>
{
    /// <summary>Whether the operation succeeded.</summary>
    public bool IsSuccess { get; init; }

    /// <summary>The value, on success.</summary>
    public T? Value { get; init; }

    /// <summary>Why it failed, for people.</summary>
    public string? Error { get; init; }

    /// <summary>Why it failed, for code (for example <c>NOT_FOUND</c>); optional.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>A success carrying <paramref name="value"/>.</summary>
    public static Result<T> Success(T value) => new() { IsSuccess = true, Value = value };

    /// <summary>A failure with a message and, optionally, a code.</summary>
    public static Result<T> Failure(string error, string? errorCode = null) =>
        new() { IsSuccess = false, Error = error, ErrorCode = errorCode };
}

/// <summary>The outcome of an operation without a value: success, or why it failed.</summary>
public class Result
{
    /// <summary>Whether the operation succeeded.</summary>
    public bool IsSuccess { get; init; }

    /// <summary>Why it failed, for people.</summary>
    public string? Error { get; init; }

    /// <summary>Why it failed, for code (for example <c>NOT_FOUND</c>); optional.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>A success.</summary>
    public static Result Success() => new() { IsSuccess = true };

    /// <summary>A failure with a message and, optionally, a code.</summary>
    public static Result Failure(string error, string? errorCode = null) =>
        new() { IsSuccess = false, Error = error, ErrorCode = errorCode };
}
