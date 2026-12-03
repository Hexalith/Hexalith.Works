using System.Collections;
using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Captures SDK recovery diagnostics across background passes without depending on internal logger types.</summary>
internal sealed class WorksReminderRecoveryLogCapture : ILoggerProvider, ILogger, ISupportExternalScope
{
    private readonly ConcurrentQueue<(int EventId, string Message, Exception? Exception,
        IReadOnlyDictionary<string, object?> Properties, IReadOnlyList<object?> ScopeValues)> _entries = new();
    private volatile IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();

    /// <summary>Gets a stable snapshot of the structured diagnostics.</summary>
    internal (int EventId, string Message, Exception? Exception, IReadOnlyDictionary<string, object?> Properties, IReadOnlyList<object?> ScopeValues)[] Entries
        => [.. _entries];

    /// <summary>Gets or sets an observer invoked at a recorded diagnostic boundary.</summary>
    internal Action<int, IReadOnlyDictionary<string, object?>>? Recorded { get; set; }

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => this;

    /// <inheritdoc/>
    public IDisposable BeginScope<TState>(TState state) where TState : notnull => _scopeProvider.Push(state);

    /// <inheritdoc/>
    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
        => _scopeProvider = scopeProvider ?? new LoggerExternalScopeProvider();

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            foreach (var (key, value) in values)
            {
                string captureKey = key;
                for (int occurrence = 2; !properties.TryAdd(captureKey, value); occurrence++)
                {
                    captureKey = $"{key}#{occurrence}";
                }
            }
        }

        var scopeValues = new List<object?>();
        _scopeProvider.ForEachScope(static (scope, captured) =>
        {
            captured.Add(scope);
            switch (scope)
            {
                case IEnumerable<KeyValuePair<string, object?>> structuredScope:
                    foreach (var (key, value) in structuredScope)
                    {
                        captured.Add(key);
                        captured.Add(value);
                    }

                    break;
                case IDictionary dictionary:
                    foreach (DictionaryEntry pair in dictionary)
                    {
                        captured.Add(pair.Key);
                        captured.Add(pair.Value);
                    }

                    break;
                case IEnumerable entries:
                    foreach (object? entry in entries)
                    {
                        if (entry is null)
                            continue;
                        Type entryType = entry.GetType();
                        if (!entryType.IsGenericType || entryType.GetGenericTypeDefinition() != typeof(KeyValuePair<,>)
                            || entryType.GenericTypeArguments[0] != typeof(string))
                            continue;
                        captured.Add(entryType.GetProperty(nameof(KeyValuePair<string, object>.Key))!.GetValue(entry));
                        captured.Add(entryType.GetProperty(nameof(KeyValuePair<string, object>.Value))!.GetValue(entry));
                    }

                    break;
            }
        }, scopeValues);
        _entries.Enqueue((eventId.Id, formatter(state, exception), exception, properties, scopeValues));
        Recorded?.Invoke(eventId.Id, properties);
    }

    /// <inheritdoc/>
    public void Dispose() { }
}
