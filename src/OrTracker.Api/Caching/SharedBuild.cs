using Microsoft.Extensions.Caching.Memory;

namespace OrTracker.Api.Caching;

/// <summary>Answers that are slow to build from HIS, built once for everyone who asks and kept for a while.</summary>
public static class SharedBuild
{
    private static readonly object Gate = new();

    /// <summary>Where a renewal that failed behind a page is logged: nobody waits for it, so no request reports it. Set at start.</summary>
    public static ILogger? Log { get; set; }

    private sealed record Last<T>(T Value, DateTime At);

    /// <summary>
    /// As <see cref="KeptAsync"/>, but nobody waits again once there is an answer: older than <paramref name="freshFor"/> it is still handed
    /// out, while one new build runs behind it, until it is <paramref name="keptFor"/> old. A new build that fails leaves the last answer.
    /// The answer must say when it was read.
    /// </summary>
    public static Task<T> KeptWhileRenewedAsync<T>(this IMemoryCache store, string key, TimeSpan freshFor, TimeSpan keptFor, Func<Task<T>> build,
        CancellationToken ct)
    {
        var lastKey = key + "|last";
        async Task<T> BuildAndKeep()
        {
            var value = await build();
            store.Set(lastKey, new Last<T>(value, DateTime.UtcNow), keptFor);
            return value;
        }
        if (!store.TryGetValue(lastKey, out Last<T>? last) || last is null)
            return store.KeptAsync(key, freshFor, BuildAndKeep, ct);
        if (DateTime.UtcNow - last.At >= freshFor)
            _ = store.KeptAsync(key, freshFor, BuildAndKeep, CancellationToken.None)
                .ContinueWith(t => Log?.LogError(t.Exception!.GetBaseException(), "Reading {CacheKey} again failed; the last answer is shown until it is too old", key),
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default); // the next view tries again
        return Task.FromResult(last.Value);
    }

    /// <summary>
    /// A build shared by key and kept for <paramref name="keptFor"/>: requests asking at the same time wait for one build (under a lock,
    /// as the cache's own get-or-create can start two). Built without the request's token: a user leaving the page must not cancel a
    /// build others wait on. A failed build is not kept: the next view tries again.
    /// </summary>
    public static Task<T> KeptAsync<T>(this IMemoryCache store, string key, TimeSpan keptFor, Func<Task<T>> build, CancellationToken ct)
    {
        Lazy<Task<T>> lazy;
        lock (Gate)
        {
            // A failed build may still be here for a moment, until the continuation below has run: it is not handed out.
            if (!store.TryGetValue(key, out lazy!) || lazy is null || (lazy.IsValueCreated && lazy.Value.IsFaulted))
            {
                lazy = new Lazy<Task<T>>(build);
                store.Set(key, lazy, keptFor);
            }
        }
        var task = lazy.Value;
        _ = task.ContinueWith(_ =>
        {
            lock (Gate) { if (store.TryGetValue(key, out Lazy<Task<T>>? kept) && ReferenceEquals(kept, lazy)) store.Remove(key); }
        }, TaskContinuationOptions.OnlyOnFaulted);
        return task.WaitAsync(ct);
    }
}
