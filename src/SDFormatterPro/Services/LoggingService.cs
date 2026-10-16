using System;
using System.IO;

namespace SDFormatterPro.Services;

public interface ILoggingService
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
    void SafetyAudit(string deviceId, string driveLetter, bool isSafe, string reason);
    string GetLogFilePath();
}

public class LoggingService : ILoggingService
{
    private readonly string _logDirectory;
    private readonly object _lockObj = new();

    public LoggingService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _logDirectory = Path.Combine(localAppData, "SDFormatterPro", "Logs");
        Directory.CreateDirectory(_logDirectory);
    }

    public string GetLogFilePath()
    {
        string fileName = $"sd_formatter_{DateTime.Now:yyyyMMdd}.log";
        return Path.Combine(_logDirectory, fileName);
    }

    public void Info(string message) => WriteEntry("INFO", message);
    public void Warn(string message) => WriteEntry("WARN", message);

    public void Error(string message, Exception? ex = null)
    {
        string fullMessage = ex == null ? message : $"{message} | Exception: {ex.Message} \n{ex.StackTrace}";
        WriteEntry("ERROR", fullMessage);
    }

    public void SafetyAudit(string deviceId, string driveLetter, bool isSafe, string reason)
    {
        string verdict = isSafe ? "ALLOWED" : "BLOCKED";
        WriteEntry("SAFETY", $"Device: {deviceId} | Drive: {driveLetter} | Verdict: {verdict} | Reason: {reason}");
    }

    private void WriteEntry(string level, string message)
    {
        try
        {
            lock (_lockObj)
            {
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(GetLogFilePath(), line);
            }
        }
        catch
        {
            // Do not fail application if logging fails
        }
    }
}
