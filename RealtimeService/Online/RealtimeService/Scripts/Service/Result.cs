﻿public readonly struct Result
{
    public readonly bool Successful;
    public readonly int ErrorCode;
    public readonly string Message;

    /// <summary>
    /// A failure that asking again will not change: the room does not exist, its name is taken, it is full.
    /// RealtimeConnectionController does not retry these. Every other failure may be retried.
    /// </summary>
    public readonly bool IsPermanent;

    private Result(bool successful, int errorCode = -1, string message = null, bool isPermanent = false)
    {
        Successful = successful;
        ErrorCode = errorCode;
        Message = message ?? string.Empty;
        IsPermanent = isPermanent;
    }

    public static Result Success => new Result(true, -1, string.Empty);
    public static Result Failure(int code, string message) => new Result(false, code, message);

    /// <summary>A failure that a retry would only get again (see <see cref="IsPermanent"/>).</summary>
    public static Result PermanentFailure(int code, string message) => new Result(false, code, message, true);

    public static implicit operator bool(Result result) => result.Successful;
}
