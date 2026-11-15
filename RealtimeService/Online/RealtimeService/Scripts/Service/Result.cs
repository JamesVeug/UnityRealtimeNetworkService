public readonly struct Result
{
    public readonly bool Successful;
    public readonly int ErrorCode;
    public readonly string Message;

    private Result(bool successful, int errorCode = -1, string message = null)
    {
        Successful = successful;
        ErrorCode = errorCode;
        Message = message ?? string.Empty;
    }

    public static Result Success => new Result(true, -1, string.Empty);
    public static Result Failure(int code, string message) => new Result(false, code, message);
    
    public static implicit operator bool(Result result) => result.Successful;
}