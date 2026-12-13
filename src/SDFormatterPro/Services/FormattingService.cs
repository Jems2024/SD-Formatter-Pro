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
        CancellationToken cancellationToken,
        int? batchSequenceNumber = null);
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
        CancellationToken cancellationToken,
        int? batchSequenceNumber = null)
    {
        var stopwatch = Stopwatch.StartNew();
        string resolvedFs = options.ResolveFileSystemForCapacity(targetDevice.CapacityBytes);
        int? seq = options.AutoNumberLabels ? batchSequenceNumber : null;
        string volumeLabel = FormatOptions.SanitizeVolumeLabel(options.VolumeLabel, resolvedFs, seq);
        string normalizedDrive = DeviceInfo.NormalizeDriveLetter(targetDevice.DriveLetter);

        _logger.Info($"Starting format request for Port {targetDevice.PortNumber} ({normalizedDrive}) - Target FS: {resolvedFs}, Label: '{volumeLabel}', DryRun: {options.IsDryRun}");

        // 1. REVALIDATE IMMEDIATELY BEFORE FORMATTING (Safety Gate)
        progress.Report(new FormatProgressInfo
        {
            Percentage = 8,
            Status = FormatJobStatus.Preparing,
            StepMessage = "Verificando seguridad..."
        });

        var freshDevice = _deviceDetector.GetDeviceByDriveLetter(normalizedDrive);
        if (freshDevice == null && !options.IsDryRun)
        {
            _logger.Warn($"Device at {normalizedDrive} was removed before formatting could start.");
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
                _logger.Warn($"Safety revalidation failed for {normalizedDrive}: {reval.TechnicalReason}");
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

        // Check Windows 32 GB FAT32 boundary proactively before touching volume
        if (FormatOptions.IsOversizedForWindowsFat32(resolvedFs, targetDevice.CapacityBytes))
        {
            const string fat32LimitMsg = "FAT32 máx. 32 GB en Windows (usa AUTO o exFAT)";
            _logger.Warn($"Blocked FAT32 on >32GB media ({targetDevice.CapacityFormatted}) at {normalizedDrive}.");
            progress.Report(new FormatProgressInfo
            {
                Percentage = 0,
                Status = FormatJobStatus.Failed,
                StepMessage = fat32LimitMsg
            });
            RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, fat32LimitMsg, options.IsDryRun);
            return FormatResult.Failed(fat32LimitMsg, stopwatch.Elapsed);
        }

        // 2. DRY-RUN MODE SIMULATION
        if (options.IsDryRun)
        {
            return await ExecuteDryRunAsync(targetDevice, options, resolvedFs, volumeLabel, progress, stopwatch, cancellationToken);
        }

        // 3. NATIVE WIN32 FMIFS FORMATTING EXECUTION (Zero PowerShell overhead, zero command injection)
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrEmpty(normalizedDrive))
            {
                return FormatResult.Failed("Sin letra de unidad asignada", stopwatch.Elapsed);
            }

            char driveChar = normalizedDrive[0];

            progress.Report(new FormatProgressInfo
            {
                Percentage = 20,
                Status = FormatJobStatus.Formatting,
                StepMessage = $"Formateando {resolvedFs}..."
            });

            int lastReportedPct = 20;
            var outcome = await Task.Run(() =>
                NativeStorageInterop.FormatVolumeNative(
                    driveChar,
                    resolvedFs,
                    volumeLabel,
                    options.QuickFormat,
                    nativePct =>
                    {
                        // Map native 0..100% into 20..82% UI range (leaving 82..100% for verification & flush)
                        int mapped = 20 + (int)Math.Round(nativePct * 0.62);
                        if (mapped > lastReportedPct)
                        {
                            lastReportedPct = mapped;
                            progress.Report(new FormatProgressInfo
                            {
                                Percentage = mapped,
                                Status = FormatJobStatus.Formatting,
                                StepMessage = $"Formateando {resolvedFs} ({mapped}%)..."
                            });
                        }
                    },
                    cancellationToken),
                cancellationToken);

            if (outcome.WasCancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (!outcome.Success)
            {
                string err = outcome.ErrorMessage ?? "Error al formatear";
                _logger.Error($"Native FMIFS FormatEx failed on {normalizedDrive}: {err}");

                if (!Directory.Exists($"{driveChar}:\\"))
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
                    StepMessage = err
                });
                RecordHistory(targetDevice, resolvedFs, false, stopwatch.Elapsed.TotalSeconds, err, false);
                return FormatResult.Failed(err, stopwatch.Elapsed);
            }

            // Quick format completes instantly in FMIFS; show smooth transition into verification
            if (lastReportedPct < 75)
            {
                progress.Report(new FormatProgressInfo
                {
                    Percentage = 75,
                    Status = FormatJobStatus.Formatting,
                    StepMessage = $"Tabla {resolvedFs} creada..."
                });
            }

            // 4. POST-FORMAT VERIFICATION & NAND CACHE FLUSH
            if (options.VerifyAfterFormat)
            {
                progress.Report(new FormatProgressInfo
                {
                    Percentage = 88,
                    Status = FormatJobStatus.Verifying,
                    StepMessage = "Verificando lectura y escritura..."
                });

                bool verified = await VerifyFormattedVolumeAsync(driveChar, resolvedFs, cancellationToken);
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

            // Always flush filesystem buffers to physical SD card NAND
            await Task.Run(() => NativeStorageInterop.FlushVolumeBuffers(driveChar), cancellationToken);

            // 5. OPTIONAL SAFE DISMOUNT & EJECT ("Lista para retirar")
            bool wasEjected = false;
            if (options.EjectAfterFormat)
            {
                progress.Report(new FormatProgressInfo
                {
                    Percentage = 96,
                    Status = FormatJobStatus.Verifying,
                    StepMessage = "Preparando extracción segura..."
                });
                wasEjected = await Task.Run(() => NativeStorageInterop.SafeDismountAndEject(driveChar), cancellationToken);
            }

            stopwatch.Stop();
            _logger.Info($"Format successful for {normalizedDrive} ({volumeLabel}, {resolvedFs}, Ejected={wasEjected}) in {stopwatch.Elapsed.TotalSeconds:F1}s.");

            string doneMessage = wasEjected ? "✓ Lista para retirar" : "✓ Formateada";
            progress.Report(new FormatProgressInfo
            {
                Percentage = 100,
                Status = FormatJobStatus.Completed,
                StepMessage = doneMessage
            });

            RecordHistory(targetDevice, resolvedFs, true, stopwatch.Elapsed.TotalSeconds, null, false);
            return FormatResult.Succeeded(stopwatch.Elapsed, resolvedFs, volumeLabel, wasEjected);
        }
        catch (OperationCanceledException)
        {
            _logger.Warn($"Format cancelled for {normalizedDrive}");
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
            _logger.Error($"IO error during format on {normalizedDrive}: {ioEx.Message}");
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
            _logger.Error($"Unexpected error formatting {normalizedDrive}", ex);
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

    private async Task<bool> VerifyFormattedVolumeAsync(char driveLetterChar, string expectedFs, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(500, cancellationToken);
            var drive = new DriveInfo($"{driveLetterChar}:\\");
            if (!drive.IsReady)
            {
                await Task.Delay(800, cancellationToken);
                drive = new DriveInfo($"{driveLetterChar}:\\");
            }

            if (!drive.IsReady) return false;

            if (!string.Equals(drive.DriveFormat, expectedFs, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warn($"Filesystem mismatch in verification: Expected {expectedFs}, got {drive.DriveFormat}");
            }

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
        _logger.Info($"Simulating format (DRY RUN) for {targetDevice.DriveLetter} ({targetDevice.CapacityFormatted}) -> {volumeLabel}");

        progress.Report(new FormatProgressInfo
        {
            Percentage = 15,
            Status = FormatJobStatus.Preparing,
            StepMessage = "Simulando preparación..."
        });
        await Task.Delay(350, cancellationToken);

        for (int p = 30; p <= 85; p += 15)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new FormatProgressInfo
            {
                Percentage = p,
                Status = FormatJobStatus.Formatting,
                StepMessage = $"Simulando {resolvedFs} ({p}%)..."
            });
            await Task.Delay(300, cancellationToken);
        }

        if (options.VerifyAfterFormat)
        {
            progress.Report(new FormatProgressInfo
            {
                Percentage = 94,
                Status = FormatJobStatus.Verifying,
                StepMessage = "Simulando verificación..."
            });
            await Task.Delay(300, cancellationToken);
        }

        stopwatch.Stop();
        string doneMsg = options.EjectAfterFormat
            ? "✓ Lista para retirar (Simulación)"
            : "✓ Formateada (Simulación)";

        progress.Report(new FormatProgressInfo
        {
            Percentage = 100,
            Status = FormatJobStatus.Completed,
            StepMessage = doneMsg
        });

        RecordHistory(targetDevice, resolvedFs, true, stopwatch.Elapsed.TotalSeconds, null, true);
        return FormatResult.Succeeded(stopwatch.Elapsed, resolvedFs, volumeLabel, options.EjectAfterFormat);
    }

    private void RecordHistory(DeviceInfo device, string newFs, bool success, double durationSec, string? error, bool isDryRun)
    {
        _history.AddEntry(new HistoryEntry
        {
            PortNumber = device.PortNumber,
            DriveLetter = DeviceInfo.NormalizeDriveLetter(device.DriveLetter),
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
