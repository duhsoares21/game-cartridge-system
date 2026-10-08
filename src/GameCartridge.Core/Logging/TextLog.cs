using System.Globalization;
using System.Text;

namespace GameCartridge.Core.Logging;

/// <summary>
/// Writes one line per entry:
/// <c>2026-10-08T12:00:00.000Z INF [Session] Cartridge inserted drive=A: cartridgeId=CP2077-001</c>.
/// Output goes to a rotating file and/or an extra sink (e.g. the console).
/// </summary>
public sealed class TextLog : ILog, IDisposable
{
    private readonly object _gate = new();
    private readonly LogLevel _minimumLevel;
    private readonly string? _directory;
    private readonly long _maxFileBytes;
    private readonly int _maxFiles;
    private readonly Action<string>? _sink;
    private readonly string _fileName;
    private StreamWriter? _writer;

    /// <param name="directory">Log folder, or null to disable file output.</param>
    /// <param name="sink">Optional extra output, e.g. <see cref="Console.WriteLine(string)"/>.</param>
    public TextLog(LogLevel minimumLevel, string? directory, Action<string>? sink = null,
        long maxFileBytes = 1024 * 1024, int maxFiles = 5, string fileName = "gcs")
    {
        _fileName = fileName;
        _minimumLevel = minimumLevel;
        _directory = directory;
        _sink = sink;
        _maxFileBytes = maxFileBytes;
        _maxFiles = maxFiles;
    }

    public bool IsEnabled(LogLevel level) => level >= _minimumLevel;

    public void Write(LogLevel level, string category, string message, Exception? exception = null,
        params (string Key, object? Value)[] properties)
    {
        if (!IsEnabled(level))
            return;

        var line = Format(level, category, message, exception, properties);

        lock (_gate)
        {
            try
            {
                _sink?.Invoke(line);
                WriteToFile(line);
            }
            catch
            {
                // Logging must never take the launcher down.
            }
        }
    }

    public void Flush()
    {
        lock (_gate)
            _writer?.Flush();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    internal static string Format(LogLevel level, string category, string message, Exception? exception,
        (string Key, object? Value)[] properties)
    {
        var builder = new StringBuilder(128);
        builder.Append(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        builder.Append(' ').Append(level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            _ => "ERR"
        });
        builder.Append(" [").Append(category).Append("] ").Append(message);

        foreach (var (key, value) in properties)
        {
            builder.Append(' ').Append(key).Append('=');
            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";
            if (text.Contains(' '))
                builder.Append('"').Append(text.Replace("\"", "'")).Append('"');
            else
                builder.Append(text);
        }

        if (exception is not null)
            builder.AppendLine().Append(exception);

        return builder.ToString();
    }

    private void WriteToFile(string line)
    {
        if (_directory is null)
            return;

        if (_writer is null)
        {
            Directory.CreateDirectory(_directory);
            _writer = new StreamWriter(new FileStream(CurrentPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                AutoFlush = true
            };
        }

        _writer.WriteLine(line);

        if (_writer.BaseStream.Length > _maxFileBytes)
            Rotate();
    }

    private string CurrentPath => Path.Combine(_directory!, _fileName + ".log");

    private void Rotate()
    {
        _writer!.Dispose();
        _writer = null;

        for (var i = _maxFiles - 1; i >= 1; i--)
        {
            var source = i == 1 ? CurrentPath : Path.Combine(_directory!, $"{_fileName}.{i - 1}.log");
            var target = Path.Combine(_directory!, $"{_fileName}.{i}.log");
            if (File.Exists(source))
                File.Move(source, target, overwrite: true);
        }
    }
}
