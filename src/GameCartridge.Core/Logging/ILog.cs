namespace GameCartridge.Core.Logging;

public enum LogLevel
{
    Trace,
    Debug,
    Information,
    Warning,
    Error
}

/// <summary>
/// Minimal structured logger. <paramref name="message"/> is a plain sentence; values go in
/// <paramref name="properties"/> so log lines stay greppable.
/// </summary>
public interface ILog
{
    bool IsEnabled(LogLevel level);

    void Write(LogLevel level, string category, string message, Exception? exception = null,
        params (string Key, object? Value)[] properties);
}

public static class LogExtensions
{
    public static void Trace(this ILog log, string category, string message, params (string, object?)[] properties) =>
        log.Write(LogLevel.Trace, category, message, null, properties);

    public static void Debug(this ILog log, string category, string message, params (string, object?)[] properties) =>
        log.Write(LogLevel.Debug, category, message, null, properties);

    public static void Info(this ILog log, string category, string message, params (string, object?)[] properties) =>
        log.Write(LogLevel.Information, category, message, null, properties);

    public static void Warn(this ILog log, string category, string message, params (string, object?)[] properties) =>
        log.Write(LogLevel.Warning, category, message, null, properties);

    public static void Error(this ILog log, string category, string message, Exception? exception = null, params (string, object?)[] properties) =>
        log.Write(LogLevel.Error, category, message, exception, properties);
}

public sealed class NullLog : ILog
{
    public static NullLog Instance { get; } = new();

    public bool IsEnabled(LogLevel level) => false;

    public void Write(LogLevel level, string category, string message, Exception? exception = null,
        params (string Key, object? Value)[] properties)
    {
    }
}
