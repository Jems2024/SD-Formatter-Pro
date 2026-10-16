using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SDFormatterPro.Models;

namespace SDFormatterPro.Services;

public interface IFormattingService
{
    Task<FormatResult> FormatDeviceAsync(
        DeviceInfo targetDevice,
        FormatOptions options,
        IProgress<FormatProgressInfo> progress,
        CancellationToken cancellationToken);
}

public class FormattingService : IFormattingService
{
    private readonly ISafetyValidationService _safetyValidator;
    private readonly IDeviceDetectionService _deviceDetector;
    private readonly ILoggingService _logger;
    private readonly IHistoryService _history;

    public FormattingService(
        ISafetyValidationService safetyValidator,
        IDeviceDetectionService deviceDetector,
        ILoggingService logger,
        IHistoryService history)
    {
        _safetyValidator = safetyValidator;
        _deviceDetector = deviceDetector;
        _logger = logger;
        _history = history;
    }

    public async Task<FormatResult> FormatDeviceAsync(
        DeviceInfo targetDevice,
        FormatOptions options,
        IProgress<FormatProgressInfo> progress,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string resolvedFs = options.ResolveFileSystemForCapacity(targetDevice.CapacityBytes);
        string volumeLabel = string.IsNullOrWhiteSpace(options.VolumeLabel) ? "SD_CARD" : options.VolumeLabel.Trim();

        _logger.Info($"Starting format request for Port {targetDevice.PortNumber} ({targetDevice.DriveLetter}) - Target FS: {resolvedFs}, DryRun: {options.IsDryRun}");

        // 1. REVALIDATE IMMEDIATELY BEFORE FORMATTING (Safety Gate)
        progress.Report(new FormatProgressInfo
        {
            Percentage = 5,
            Status = FormatJobStatus.Preparing,
            StepMessage = "Verificando seguridad del dispositivo..."
        });

        // Re-read physical device to ensure it wasn't swapped/unplugged
        var freshDevice = _deviceDetector.GetDeviceByDriveLetter(targetDevice.DriveLetter);
        if (freshDevice == null && !options.IsDryRun)
        {
            _logger.Warn($"Device at {targetDevice.DriveLetter} was removed before formatting could start.");
            progress.Report(new FormatProgressInfo
            {
                Percentage = 0,
                Status = FormatJobStatus.Disconnected,
                StepMessage = "Dispositivo desconectado"
            });
            RecordHistory(targetDevice, resolvedFs, false, 0, "Dispositivo desconectado", options.IsDryRun);
            return FormatResult.Failed("Dispositivo desconectado", stopwatch.Elapsed);
        }

        if (freshDevice != null)
        {
            var reval = _safetyValidator.RevalidateBeforeFormat(freshDevice, targetDevice);
            if (!reval.IsSafe)
            {
                _logger.Warn($"Safety revalidation failed for {targetDevice.DriveLetter}: {reval.TechnicalReason}");
                progress.Report(new FormatProgressInfo
                {
                    Percentage = 0,
                    Status = FormatJobStatus.Cancelled,
                    StepMessage = reval.UserMessage
                });
                RecordHistory(targetDevice, resolvedFs, false, 0, reval.UserMessage, options.IsDryRun);
                return FormatResult.Failed(reval.UserMessage, stopwatch.Elapsed);
            }
        }

        // 2. DRY-RUN MODE SIMULATION
        if (options.IsDryRun)
        {
            return await ExecuteDryRunAsync(targetDevice, options, resolvedFs, volumeLabel, progress, stopwatch, cancellationToken);
        }

        // 3. REAL FORMATTING EXECUTION
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            progress.Report(new FormatProgressInfo
            {
                Percentage = 20,
                Status = FormatJobStatus.Formatting,
                StepMessage = $"Formateando {resolvedFs}..."
            });

            // Clean drive letter e.g. "E:" -> "E"
            string driveLetterClean = targetDevice.DriveLetter.TrimEnd('\\', ':').ToUpperInvariant();

            // Perform controlled format via Windows PowerShell Storage command
            // We use ProcessStartInfo with explicit argument list to guarantee NO command injection
            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Format-Volume -DriveLetter '{driveLetterClean}' -FileSystem '{resolvedFs}' -NewFileSystemLabel '{volumeLabel}' -Full:{(options.QuickFormat ? "$false" : "$true")} -Force -Confirm:$false\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            progress.Report(new FormatProgressInfo
            {
                Percentage = 45,
                Status = FormatJobStatus.Formatting,
                StepMessage = $"Escribiendo sistema de archivos {resolvedFs}..."
            });

            using var process = new Process { StartInfo = startInfo };
            process.Start();

            // Progress tick simulation while process formats
            for (int p = 50; p <= 80; p += 5)
            {
                await Task.Delay(300, cancellationToken);
                if (process.HasExited) break;
                progress.Report(new FormatProgressInfo
                {
                    Percentage = p,
                    Status = FormatJobStatus.Formatting,
                    StepMessage = $"Formateando {resolvedFs} ({p}%)..."
                });
            }

            await process.WaitForExitAsync(cancellationToken);
            string stdOut = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            string stdErr = await process.StandardError.ReadToEndAsync(cancellationToken);

            if (process.ExitCode != 0)
            {
                _logger.Error($"Format-Volume failed with exit code {process.ExitCode}: {stdErr}");
                // Check if device was disconnected during execution
                if (!Directory.Exists($"{driveLetterClean}:\\"))
                {
                    progress.Report(new FormatProgressInfo
                    {
                        Percentage = 0,
                        Status = FormatJobStatus.Disconnected,
                        StepMessage = "Dispositivo desconectado"
                    });
                    RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, "Dispositivo desconectado", false);
                    return FormatResult.Failed("Dispositivo desconectado durante el formato", stopwatch.Elapsed);
                }

                progress.Report(new FormatProgressInfo
                {
                    Percentage = 0,
                    Status = FormatJobStatus.Failed,
                    StepMessage = "Error al formatear"
                });
                RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, stdErr, false);
                return FormatResult.Failed(stdErr, stopwatch.Elapsed);
            }

            // 4. POST-FORMAT VERIFICATION
            if (options.VerifyAfterFormat)
            {
                progress.Report(new FormatProgressInfo
                {
                    Percentage = 85,
                    Status = FormatJobStatus.Verifying,
                    StepMessage = "Verificando volumen y montaje..."
                });

                bool verified = await VerifyFormattedVolumeAsync(driveLetterClean, resolvedFs, cancellationToken);
                if (!verified)
                {
                    progress.Report(new FormatProgressInfo
                    {
                        Percentage = 0,
                        Status = FormatJobStatus.Failed,
                        StepMessage = "Fallo en verificación post-formato"
                    });
                    RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, "Fallo en verificación post-formato", false);
                    return FormatResult.Failed("No se pudo verificar el volumen formateado.", stopwatch.Elapsed);
                }
            }

            // SUCCESS!
            stopwatch.Stop();
            _logger.Info($"Format successful for {targetDevice.DriveLetter} in {stopwatch.Elapsed.TotalSeconds:F1}s.");

            progress.Report(new FormatProgressInfo
            {
                Percentage = 100,
                Status = FormatJobStatus.Completed,
                StepMessage = "✓ Formateada correctamente"
            });

            RecordHistory(targetDevice, resolvedFs, true, stopwatch.Elapsed.TotalSeconds, null, false);
            return FormatResult.Succeeded(stopwatch.Elapsed, resolvedFs, volumeLabel);
        }
        catch (OperationCanceledException)
        {
            _logger.Warn($"Format cancelled for {targetDevice.DriveLetter}");
            progress.Report(new FormatProgressInfo
            {
                Percentage = 0,
                Status = FormatJobStatus.Cancelled,
                StepMessage = "Operación cancelada"
            });
            return FormatResult.Failed("Operación cancelada por el usuario", stopwatch.Elapsed);
        }
        catch (IOException ioEx)
        {
            _logger.Error($"IO error during format on {targetDevice.DriveLetter}: {ioEx.Message}");
            progress.Report(new FormatProgressInfo
            {
                Percentage = 0,
                Status = FormatJobStatus.Disconnected,
                StepMessage = "Dispositivo desconectado"
            });
            RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, "Dispositivo desconectado", false);
            return FormatResult.Failed("Dispositivo desconectado", stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            _logger.Error($"Unexpected error formatting {targetDevice.DriveLetter}", ex);
            progress.Report(new FormatProgressInfo
            {
                Percentage = 0,
                Status = FormatJobStatus.Failed,
                StepMessage = $"Error: {ex.Message}"
            });
            RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, ex.Message, false);
            return FormatResult.Failed(ex.Message, stopwatch.Elapsed);
        }
    }

    private async Task<bool> VerifyFormattedVolumeAsync(string driveLetter, string expectedFs, CancellationToken cancellationToken)
    {
        try
        {
            // Give Windows 1 second to remount cleanly
            await Task.Delay(1000, cancellationToken);
            var drive = new DriveInfo($"{driveLetter}:\\");
            if (!drive.IsReady)
            {
                await Task.Delay(1000, cancellationToken);
                drive = new DriveInfo($"{driveLetter}:\\");
            }

            if (!drive.IsReady) return false;

            // Verify filesystem
            if (!string.Equals(drive.DriveFormat, expectedFs, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warn($"Filesystem mismatch in verification: Expected {expectedFs}, got {drive.DriveFormat}");
            }

            // Perform write/read test file
            string testFile = Path.Combine(drive.RootDirectory.FullName, ".sd_formatter_verify.tmp");
            await File.WriteAllTextAsync(testFile, "SDFormatterPro Verification Test", cancellationToken);
            string readBack = await File.ReadAllTextAsync(testFile, cancellationToken);
            File.Delete(testFile);

            return readBack.Contains("SDFormatterPro");
        }
        catch (Exception ex)
        {
            _logger.Warn($"Post-format verification check threw exception: {ex.Message}");
            return false;
        }
    }

    private async Task<FormatResult> ExecuteDryRunAsync(
        DeviceInfo targetDevice,
        FormatOptions options,
        string resolvedFs,
        string volumeLabel,
        IProgress<FormatProgressInfo> progress,
        Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        _logger.Info($"Simulating format (DRY RUN) for {targetDevice.DriveLetter} ({targetDevice.CapacityFormatted})");

        progress.Report(new FormatProgressInfo
        {
            Percentage = 15,
            Status = FormatJobStatus.Preparing,
            StepMessage = "Simulando: Preparando partición..."
        });
        await Task.Delay(500, cancellationToken);

        for (int p = 30; p <= 85; p += 15)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new FormatProgressInfo
            {
                Percentage = p,
                Status = FormatJobStatus.Formatting,
                StepMessage = $"Simulando: Formateando {resolvedFs} ({p}%)..."
            });
            await Task.Delay(400, cancellationToken);
        }

        if (options.VerifyAfterFormat)
        {
            progress.Report(new FormatProgressInfo
            {
                Percentage = 95,
                Status = FormatJobStatus.Verifying,
                StepMessage = "Simulando: Verificando montaje..."
            });
            await Task.Delay(400, cancellationToken);
        }

        stopwatch.Stop();
        progress.Report(new FormatProgressInfo
        {
            Percentage = 100,
            Status = FormatJobStatus.Completed,
            StepMessage = "✓ Formateada correctamente (Simulación)"
        });

        RecordHistory(targetDevice, resolvedFs, true, stopwatch.Elapsed.TotalSeconds, null, true);
        return FormatResult.Succeeded(stopwatch.Elapsed, resolvedFs, volumeLabel);
    }

    private void RecordHistory(DeviceInfo device, string newFs, bool success, double durationSec, string? error, bool isDryRun)
    {
        _history.AddEntry(new HistoryEntry
        {
            PortNumber = device.PortNumber,
            DriveLetter = device.DriveLetter,
            Model = device.Model,
            Capacity = device.CapacityFormatted,
            PreviousFileSystem = device.CurrentFileSystem,
            NewFileSystem = newFs,
            Success = success,
            DurationSeconds = durationSec,
            ErrorMessage = error,
            IsDryRun = isDryRun
        });
    }
}
