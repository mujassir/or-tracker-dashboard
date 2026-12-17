using System.Collections.Concurrent;

namespace OrTracker.Api.Auth;

/// <summary>One sign-in attempt, for the profile's "recent sign-ins" (no password, no code, no token).</summary>
public sealed record SignInAttempt
{
    public DateTime Time { get; init; } = DateTime.Now;
    public required string UserName { get; init; }
    /// <summary>"settings" (the backup login), "vida" (a VIDA token this server accepted) or "browser" (reported by the browser).</summary>
    public required string Via { get; init; }
    /// <summary>
    /// signed-in, wrong-password, token-refused; reported by the browser: otp-required, otp-wrong, vida-refused, vida-unreachable.
    /// </summary>
    public required string Outcome { get; init; }
    public int? MemberId { get; init; }
    public string? MemberLookup { get; init; }
    public VidaTrace? Trace { get; init; }
    public string? RemoteIp { get; init; }
    public string? UserAgent { get; init; }
}

/// <summary>
/// The last sign-in attempts, in memory (cleared when the app restarts; the log file keeps them all). For finding out on the server
/// why a user cannot sign in, without asking them to try again while someone reads the log.
/// </summary>
public sealed class SignInLog
{
    private const int Keep = 100;
    private readonly ConcurrentQueue<SignInAttempt> _items = new();

    public void Add(SignInAttempt a)
    {
        _items.Enqueue(a);
        while (_items.Count > Keep && _items.TryDequeue(out _)) { }
    }

    /// <summary>The newest first.</summary>
    public IReadOnlyList<SignInAttempt> Recent(int count = 50) => _items.Reverse().Take(count).ToList();
}
