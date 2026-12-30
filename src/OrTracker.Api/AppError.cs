namespace OrTracker.Api;

/// <summary>An error the user can act on; the API answers it with its status and message as JSON.</summary>
public sealed class AppError(int status, string message, string? code = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code => code ?? Status switch
    {
        400 => "INVALID", 401 => "UNAUTHORIZED", 403 => "FORBIDDEN", 404 => "NOT_FOUND", 503 => "HIS_UNAVAILABLE", _ => "ERROR",
    };
    public static AppError Invalid(string message) => new(400, message);
    public static AppError NotFound(string message) => new(404, message);
    public static AppError Unauthorized(string message) => new(401, message);
    public static AppError Forbidden(string message) => new(403, message);
    public static AppError HisUnavailable(string message) => new(503, message);
    /// <summary>Another service the app needs is down (503), with its own code, such as VIDA_UNAVAILABLE.</summary>
    public static AppError ServiceUnavailable(string code, string message) => new(503, message, code);
}
