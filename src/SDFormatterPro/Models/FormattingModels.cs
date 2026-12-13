using System;

namespace SDFormatterPro.Models;

public class FormatProgressInfo
{
    public double Percentage { get; set; }
    public string StepMessage { get; set; } = string.Empty;
    public FormatJobStatus Status { get; set; } = FormatJobStatus.Idle;
}

public class FormatResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public TimeSpan Duration { get; set; }
    public string NewFileSystem { get; set; } = string.Empty;
    public string NewVolumeLabel { get; set; } = string.Empty;
    public bool WasEjected { get; set; }

    public static FormatResult Succeeded(TimeSpan duration, string fileSystem, string label, bool wasEjected = false) =>
        new()
        {
            Success = true,
            Duration = duration,
            NewFileSystem = fileSystem,
            NewVolumeLabel = label,
            WasEjected = wasEjected
        };

    public static FormatResult Failed(string error, TimeSpan duration) =>
        new()
        {
            Success = false,
            ErrorMessage = error,
            Duration = duration
        };
}

public class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public int PortNumber { get; set; }
    public string DriveLetter { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Capacity { get; set; } = string.Empty;
    public string PreviousFileSystem { get; set; } = string.Empty;
    public string NewFileSystem { get; set; } = string.Empty;
    public bool Success { get; set; }
    public double DurationSeconds { get; set; }
    public string? ErrorMessage { get; set; }
    public bool IsDryRun { get; set; }
}

public class AppSettings
{
    public int MaxParallelFormats { get; set; } = 4;
    public TargetFileSystem DefaultFileSystem { get; set; } = TargetFileSystem.exFAT;
    public string DefaultVolumeLabel { get; set; } = "SD_CARD";
    public bool AutoNumberLabels { get; set; } = false;
    public bool QuickFormatDefault { get; set; } = true;
    public bool VerifyAfterFormat { get; set; } = true;
    public bool EjectAfterFormat { get; set; } = false;
    public int AutoRefreshIntervalSeconds { get; set; } = 15;
    public bool IsDryRun { get; set; } = false;
}
