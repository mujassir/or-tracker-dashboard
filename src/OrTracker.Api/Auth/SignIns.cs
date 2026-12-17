using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace OrTracker.Api.Auth;

/// <summary>One sign-in attempt, for the profile's "recent sign-ins" (no password, no code, no token).</summary>
public sealed record SignInAttempt
{
    public DateTime Time { get; init; } = DateTime.Now;
    public required string UserName { get; init; }
    /// <summary>"settings" (the backup login), "vida" or "otp" (the one-time code step).</summary>
    public required string Via { get; init; }
    /// <summary>signed-in, wrong-password, otp-required, otp-wrong, otp-expired, vida-unreachable, vida-off.</summary>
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

/// <summary>A sign-in waiting for its one-time code: who, what VIDA's first answer gave to send back, and how many codes were tried.</summary>
public sealed class OtpChallenge
{
    public required string Id { get; init; }
    public required string UserName { get; init; }
    public required IReadOnlyDictionary<string, string> Carry { get; init; }
    public DateTime Expires { get; init; }
    public int Attempts { get; set; }
}

/// <summary>
/// Sign-ins waiting for a one-time code, kept on the server (the carried fields may be tokens: they never go to the browser).
/// The browser only gets a random id. Each expires after Vida:Otp:ExpiryMinutes and allows Vida:Otp:MaxAttempts codes.
/// </summary>
public sealed class OtpChallenges(IOptions<VidaOptions> options)
{
    private readonly VidaOtpOptions _o = options.Value.Otp;
    private readonly ConcurrentDictionary<string, OtpChallenge> _items = new();

    public int MaxAttempts => Math.Max(1, _o.MaxAttempts);

    public OtpChallenge Start(string userName, IReadOnlyDictionary<string, string> carry)
    {
        foreach (var old in _items.Where(i => i.Value.Expires < DateTime.UtcNow || i.Value.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase)))
            _items.TryRemove(old.Key, out _);
        var c = new OtpChallenge
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)),
            UserName = userName,
            Carry = carry,
            Expires = DateTime.UtcNow.AddMinutes(Math.Clamp(_o.ExpiryMinutes, 1, 30)),
        };
        _items[c.Id] = c;
        return c;
    }

    /// <summary>The waiting sign-in of this id and user, or null when there is none (expired, used, or another user's).</summary>
    public OtpChallenge? Find(string? id, string userName)
    {
        if (string.IsNullOrEmpty(id) || !_items.TryGetValue(id, out var c)) return null;
        if (c.Expires < DateTime.UtcNow) { _items.TryRemove(id, out _); return null; }
        return c.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase) ? c : null;
    }

    public void End(string id) => _items.TryRemove(id, out _);
}
