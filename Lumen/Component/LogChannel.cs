using System;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;

namespace Lumen.Component;

internal sealed class LogChannel
{
    private readonly string _name;
    private readonly string _logPath;
    private readonly object _lock = new();

    private ManualLogSource? _bepSource;
    private bool _isInitialized;
    private bool _writeFailureReported;

    public LogChannel(string name)
    {
        _name = name;
        _logPath = Path.Combine(Paths.GameRootPath, name + ".txt");
    }

    public void Initialize()
    {
        ManualLogSource source;
        string? writeFailure = null;

        lock (_lock)
        {
            source = _bepSource ??= BepInEx.Logging.Logger.CreateLogSource(_name);
            try
            {
                File.WriteAllText(_logPath, string.Empty);
#if DEBUG
                string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                File.AppendAllText(_logPath, $"=====[Log started at {timestamp}]====={Environment.NewLine}");
#endif
                _writeFailureReported = false;
            }
            catch (Exception ex)
            {
                writeFailure = ex.Message;
            }

            _isInitialized = true;
        }

        if (writeFailure != null)
            Forward(source, LogLevel.Warning, $"无法初始化 {_name} 日志文件（{_logPath}）：{writeFailure}");
    }

    public void Info(string content) => Write(content, LogLevel.Info);

    public void Warning(string content) => Write(content, LogLevel.Warning);

    public void Error(string content, Exception? ex = null) => Write(FormatError(content, ex), LogLevel.Error);

    public void ClearLog()
    {
        ManualLogSource? source;
        string? writeFailure = null;

        lock (_lock)
        {
            source = _bepSource;
            try
            {
                File.WriteAllText(_logPath, string.Empty);
                _writeFailureReported = false;
            }
            catch (Exception ex)
            {
                writeFailure = ex.Message;
            }
        }

        if (writeFailure != null && source != null)
            Forward(source, LogLevel.Warning, $"无法清空 {_name} 日志文件（{_logPath}）：{writeFailure}");
    }

    private void Write(string message, LogLevel level)
    {
        string timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string line = $"[{timestamp} | {level}] {message}{Environment.NewLine}";
        ManualLogSource? source;
        string? writeFailure = null;

        lock (_lock)
        {
            if (!_isInitialized)
                return;

            source = _bepSource;
            try
            {
                File.AppendAllText(_logPath, line);
                _writeFailureReported = false;
            }
            catch (Exception ex)
            {
                if (!_writeFailureReported)
                {
                    _writeFailureReported = true;
                    writeFailure = ex.Message;
                }
            }
        }

        if (writeFailure != null && source != null)
            Forward(source, LogLevel.Warning, $"无法写入 {_name} 日志文件（{_logPath}）：{writeFailure}");

        if (source != null)
            Forward(source, level, message);
    }

    private static string FormatError(string content, Exception? ex)
    {
        if (ex == null)
            return content ?? string.Empty;

        var sb = new StringBuilder(content ?? string.Empty);
        AppendException(sb, ex, 0);

        var inner = ex.InnerException;
        int depth = 0;
        while (inner != null)
        {
            depth++;
            AppendException(sb, inner, depth);
            inner = inner.InnerException;
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendException(StringBuilder sb, Exception ex, int depth)
    {
        sb.AppendLine();
        if (depth > 0)
            sb.AppendLine($"  --- Inner[{depth}] ---");
        sb.AppendLine($"  Type    : {ex.GetType().FullName}");
        sb.AppendLine($"  Message : {ex.Message}");
        sb.AppendLine($"  Stack   : {ex.StackTrace}");
    }

    private static void Forward(ManualLogSource source, LogLevel level, string message)
    {
        try
        {
            switch (level)
            {
                case LogLevel.Info:
                    source.LogInfo(message);
                    break;
                case LogLevel.Warning:
                    source.LogWarning(message);
                    break;
                case LogLevel.Error:
                    source.LogError(message);
                    break;
                default:
                    source.LogInfo(message);
                    break;
            }
        }
        catch
        {
        }
    }
}
