namespace OrTracker.Api;

/// <summary>An error the user can act on; the API answers it with its status and message as JSON.</summary>
public sealed class AppError(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code => Status switch
    {
        400 => "INVALID", 401 => "UNAUTHORIZED", 403 => "FORBIDDEN", 404 => "NOT_FOUND", 503 => "HIS_UNAVAILABLE", _ => "ERROR",
    };
    public static AppError Invalid(string message) => new(400, message);
    public static AppError NotFound(string message) => new(404, message);
    public static AppError Unauthorized(string message) => new(401, message);
    public static AppError HisUnavailable(string message) => new(503, message);
}
