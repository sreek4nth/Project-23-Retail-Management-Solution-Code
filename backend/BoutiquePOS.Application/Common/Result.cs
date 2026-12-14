namespace BoutiquePOS.Application.Common;

public class Result<T>
{
    public bool IsSuccess { get; private set; }
    public T? Data { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Optional machine-readable failure code (C1). Null for ordinary failures.</summary>
    public string? Code { get; private set; }

    private Result(bool isSuccess, T? data, string? error, string? code = null)
    {
        IsSuccess = isSuccess;
        Data = data;
        Error = error;
        Code = code;
    }

    public static Result<T> Success(T data) => new(true, data, null);
    public static Result<T> Failure(string error) => new(false, default, error);
    public static Result<T> Failure(string error, string code) => new(false, default, error, code);
}
