using System.Text;

namespace DeskTodoWidget.Services;

/// <summary>
/// Appends unexpected exception details to a local log file so a crash can be diagnosed
/// without a debugger attached. Logging never throws: any failure is swallowed on purpose,
/// because a failing crash reporter must not mask the original error.
/// </summary>
internal static class CrashLog
{
    private static readonly string LogDirectory = ResolveDirectory();

    public static string Directory => LogDirectory;

    private static string ResolveDirectory()
    {
        try
        {
#if PORTABLE
            return Path.Combine(AppContext.BaseDirectory, "Data", "crash-logs");
#else
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DeskTodoWidget",
                "crash-logs");
#endif
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return Path.Combine(Path.GetTempPath(), "DeskTodoWidget-crash-logs");
        }
    }

    /// <summary>Writes one crash entry. Returns the log path, or null when it could not be written.</summary>
    public static string? Write(string source, Exception exception)
    {
        try
        {
            System.IO.Directory.CreateDirectory(LogDirectory);
            var file = Path.Combine(LogDirectory, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
            var builder = new StringBuilder();
            builder.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
            builder.AppendLine($"来源：{source}");
            builder.AppendLine($"版本：{typeof(CrashLog).Assembly.GetName().Version}");
            builder.AppendLine($"系统：{Environment.OSVersion} / .NET {Environment.Version}");
            builder.AppendLine(new string('-', 48));
            builder.AppendLine(exception.ToString());
            File.WriteAllText(file, builder.ToString(), Encoding.UTF8);
            Prune();
            return file;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Keeps only the most recent 20 crash logs.</summary>
    private static void Prune()
    {
        try
        {
            foreach (var old in System.IO.Directory.GetFiles(LogDirectory, "crash-*.log")
                         .OrderByDescending(Path.GetFileName)
                         .Skip(20))
            {
                try { File.Delete(old); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
