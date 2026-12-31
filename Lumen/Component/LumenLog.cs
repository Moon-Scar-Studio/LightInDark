using System;

namespace Lumen.Component;
public static class LumenLog
{
    private static readonly LogChannel Channel = new(nameof(LumenLog));

    public static void Initialize() => Channel.Initialize();

    public static void Info(string content) => Channel.Info(content);

    public static void Warning(string content) => Channel.Warning(content);

    public static void Error(string content, Exception? ex = null) => Channel.Error(content, ex);

    public static void ClearLog() => Channel.ClearLog();
}
