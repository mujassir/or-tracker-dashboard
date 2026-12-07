using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace OrTracker.Api.Logging;

/// <summary>
/// Where the log files go and how long they are kept ("Logging:File" section, and "LogFolder").
/// On IIS the console goes nowhere, so this is the log to collect when something goes wrong.
/// </summary>
public sealed class FileLogOptions
{
    /// <summary>The folder for the log files. Default: "logs" next to the app (the folder the IIS package ships).</summary>
    public string Folder { get; set; } = "logs";
    /// <summary>Days of log files to keep; older ones are deleted.</summary>
    public int RetainDays { get; set; } = 30;
}

/// <summary>
/// Writes log entries to one file per day (ortracker-yyyy-MM-dd.log), with the request scope (reference id, method, path, user)
/// and the full exception. No dependencies; a lock is enough for this app's volume. The levels follow the "Logging:LogLevel" settings.
/// </summary>
[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly string _folder;
    private readonly int _retainDays;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();
    private StreamWriter? _writer;
    private DateOnly _day;

    public FileLoggerProvider(string folder, int retainDays)
    {
        _folder = folder;
        _retainDays = Math.Max(1, retainDays);
        Directory.CreateDirectory(_folder);
    }

    public string Folder => _folder;

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new FileLogger(c, this));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    internal IExternalScopeProvider Scopes => _scopes;

    internal void Write(string line)
    {
        lock (_gate)
        {
            try
            {
                var today = DateOnly.FromDateTime(DateTime.Now);
                if (_writer is null || today != _day)
                {
                    _writer?.Dispose();
                    _day = today;
                    var path = Path.Combine(_folder, $"ortracker-{today:yyyy-MM-dd}.log");
                    var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    Prune();
                }
                _writer.Write(line);
            }
            catch (IOException) { /* a log that cannot be written must never take the app down */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void Prune()
    {
        var cutoff = DateTime.Now.Date.AddDays(-_retainDays);
        foreach (var f in Directory.EnumerateFiles(_folder, "ortracker-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(f)["ortracker-".Length..];
            if (DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < cutoff)
            {
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) { _writer?.Dispose(); _writer = null; }
    }
}

internal sealed class FileLogger(string category, FileLoggerProvider provider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => provider.Scopes.Push(state);

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var sb = new StringBuilder();
        sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
          .Append(' ').Append(Level(logLevel)).Append(' ').Append(category);
        provider.Scopes.ForEachScope((scope, b) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var (k, v) in pairs)
                    if (v is not null && !Skipped.Contains(k)) b.Append(' ').Append(k).Append('=').Append(v);
            }
            else if (scope is not null) b.Append(" [").Append(scope).Append(']');
        }, sb);
        sb.Append(" | ").Append(formatter(state, exception)).AppendLine();
        if (exception is not null) sb.Append(exception).AppendLine();
        provider.Write(sb.ToString());
    }

    // Message templates and distributed-tracing ids (no tracing here) only make the lines longer.
    private static readonly HashSet<string> Skipped = ["{OriginalFormat}", "SpanId", "TraceId", "ParentId"];

    private static string Level(LogLevel l) => l switch
    {
        LogLevel.Trace => "TRACE", LogLevel.Debug => "DEBUG", LogLevel.Information => "INFO ",
        LogLevel.Warning => "WARN ", LogLevel.Error => "ERROR", LogLevel.Critical => "CRIT ", _ => "     ",
    };
}
