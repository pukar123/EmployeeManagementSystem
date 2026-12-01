using Microsoft.Extensions.Logging;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// A logger that keeps every entry in memory. Register it for one closed type (for example
/// <c>services.AddSingleton&lt;ILogger&lt;X&gt;&gt;(recorder)</c>) to read what that class logged; the API's Serilog
/// set-up is not involved.
/// </summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly List<(LogLevel Level, string Message)> _entries = [];
    private readonly object _gate = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries
    {
        get
        {
            lock (_gate)
                return _entries.ToList();
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_gate)
            _entries.Add((logLevel, formatter(state, exception)));
    }
}
