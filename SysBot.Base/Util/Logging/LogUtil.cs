using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace SysBot.Base;

/// <summary>
/// Logic wrapper to handle logging (via NLog).
/// </summary>
public static class LogUtil
{
    private static readonly string WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath)!;
    private static readonly ConcurrentDictionary<string, Logger> GameLoggers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock ConfigLock = new();
    private static readonly AsyncLocal<string?> CurrentGameTag = new();

    /// <summary>
    /// Ambient game tag for the current async execution flow (e.g. "SV", "LZA", "BDSP").
    /// Automatically flows across awaits inside bot loops and Discord command handlers.
    /// </summary>
    public static string? CurrentGame
    {
        get => CurrentGameTag.Value;
        set => CurrentGameTag.Value = value;
    }

    /// <summary>
    /// Optional resolver that maps a log identity (e.g. Switch IP/label) to a game tag (e.g. "SV", "LZA")
    /// for routing logs to per-game files (<c>logs/SysBotLog_{tag}.txt</c>).
    /// </summary>
    public static Func<string, string?>? GameTagResolver { get; set; }

    /// <summary>
    /// Resolves the game tag for a log entry, preferring explicit identity resolution and falling back to <see cref="CurrentGame"/>.
    /// </summary>
    public static string? ResolveGameTag(string identity)
    {
        var resolved = GameTagResolver?.Invoke(identity);
        return !string.IsNullOrWhiteSpace(resolved) ? resolved : CurrentGameTag.Value;
    }

    static LogUtil()
    {
        if (!LogConfig.LoggingEnabled)
            return;

        var config = new LoggingConfiguration();
        Directory.CreateDirectory(Path.Combine(WorkingDirectory, "logs"));
        var logfile = CreateFileTarget("logfile", "SysBotLog");
        config.AddRule(LogLevel.Debug, LogLevel.Fatal, logfile, nameof(LogUtil), final: true);
        config.AddRule(LogLevel.Debug, LogLevel.Fatal, logfile);
        LogManager.Configuration = config;
    }

    private static FileTarget CreateFileTarget(string targetName, string filePrefix) => new(targetName)
    {
        FileName = Path.Combine(WorkingDirectory, "logs", $"{filePrefix}.txt"),

        ArchiveEvery = FileArchivePeriod.Day,
        ArchiveSuffixFormat = "{1:yyyy-MM-dd}",
        ArchiveFileName = Path.Combine(WorkingDirectory, "logs", $"{filePrefix}.{{#}}.txt"),
        ArchiveAboveSize = 104857600, // 100MB (never)
        MaxArchiveFiles = LogConfig.MaxArchiveFiles,
        Encoding = Encoding.Unicode,
        WriteBom = true,
    };

    private static Logger GetLogger(string? gameTag)
    {
        if (string.IsNullOrWhiteSpace(gameTag) || !LogConfig.LoggingEnabled)
            return Logger;

        return GameLoggers.GetOrAdd(gameTag, static tag =>
        {
            var loggerName = $"GameLog.{tag}";
            lock (ConfigLock)
            {
                var config = LogManager.Configuration ?? new LoggingConfiguration();
                Directory.CreateDirectory(Path.Combine(WorkingDirectory, "logs"));
                var targetName = $"logfile_{tag}";
                if (config.FindTargetByName(targetName) is null)
                {
                    var target = CreateFileTarget(targetName, $"SysBotLog_{tag}");
                    config.AddTarget(target);
                    config.LoggingRules.Insert(0, new LoggingRule(loggerName, LogLevel.Debug, LogLevel.Fatal, target) { Final = true });
                    LogManager.Configuration = config;
                }
            }
            return LogManager.GetLogger(loggerName);
        });
    }

    private static Logger GetLoggerForIdentity(string identity)
    {
        var tag = ResolveGameTag(identity);
        return GetLogger(tag);
    }

    private static readonly Logger Logger = LogManager.GetLogger(nameof(LogUtil));
    public static void LogText(string message) => Logger.Log(LogLevel.Info, message);
    public static void LogText(string message, string? gameTag) => GetLogger(gameTag).Log(LogLevel.Info, message);

    // hook in here if you want to forward the message elsewhere???
    public static readonly List<ILogForwarder> Forwarders = [];

    public static DateTime LastLogged { get; private set; } = DateTime.Now;

    public static void LogError(string message, [CallerMemberName] string identity ="")
    {
        GetLoggerForIdentity(identity).Log(LogLevel.Error, $"{identity} {message}");
        Log(message, identity);
    }

    public static void LogInfo(string message, [CallerMemberName] string identity = "")
    {
        GetLoggerForIdentity(identity).Log(LogLevel.Info, $"{identity} {message}");
        Log(message, identity);
    }

    private static void Log(string message, [CallerMemberName] string identity = "")
    {
        foreach (var fwd in Forwarders)
        {
            try
            {
                fwd.Forward(message, identity);
            }
            catch (Exception ex)
            {
                Logger.Log(LogLevel.Error, $"Failed to forward log from {identity} - {message}");
                Logger.Log(LogLevel.Error, ex);
            }
        }

        LastLogged = DateTime.Now;
    }

    public static void LogSafe(Exception exception, [CallerMemberName] string identity = "")
    {
        var log = GetLoggerForIdentity(identity);
        log.Log(LogLevel.Error, $"Exception from {identity}:");
        log.Log(LogLevel.Error, exception);

        var err = exception.InnerException;
        while (err is not null)
        {
            log.Log(LogLevel.Error, err);
            err = err.InnerException;
        }
    }
}
