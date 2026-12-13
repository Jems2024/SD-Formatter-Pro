using System;
using System.IO;
using System.Linq;
using SDFormatterPro.Models;

namespace SDFormatterPro.Services;

public interface ISafetyValidationService
{
    /// <summary>
    /// Centralized safety evaluation function. Returns Safe only if 100% confident
    /// that the device is an allowed removable SD/flash storage media.
    /// </summary>
    SafetyValidationResult EvaluateDevice(DeviceInfo device);

    /// <summary>
    /// Quick boolean check. Returns true ONLY if device is confirmed safe.
    /// </summary>
    bool IsSafeFormattingTarget(DeviceInfo device);

    /// <summary>
    /// Revalidates that the device currently connected physically matches the original target
    /// right before a destructive operation starts.
    /// </summary>
    SafetyValidationResult RevalidateBeforeFormat(DeviceInfo currentDevice, DeviceInfo originalSnapshot);
}

public class SafetyValidationService : ISafetyValidationService
{
    private readonly ILoggingService _logger;
    private static readonly string SystemDriveLetter = GetSystemDriveLetter();

    // Known strings identifying fixed external SSDs/HDDs that should require review
    private static readonly string[] ExternalFixedDriveKeywords = new[]
    {
        "SSD", "NVME", "HARDDISK", "HDD", "PASSPORT", "ELEMENTS",
        "T5", "T7", "T9", "EXTREME PRO", "EXTREME PORTABLE", "SHIELD",
        "BACKUP PLUS", "EXPANSION", "STOREJET", "CANVIO", "RUGGED"
    };

    public SafetyValidationService(ILoggingService logger)
    {
        _logger = logger;
    }

    private static string GetSystemDriveLetter()
    {
        try
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string root = Path.GetPathRoot(winDir) ?? "C:\\";
            return root.TrimEnd('\\').ToUpperInvariant();
        }
        catch
        {
            return "C:";
        }
    }

    public bool IsSafeFormattingTarget(DeviceInfo device)
    {
        return EvaluateDevice(device).IsSafe;
    }

    public SafetyValidationResult EvaluateDevice(DeviceInfo device)
    {
        if (device == null)
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.Unsafe,
                "Dispositivo nulo o inválido",
                "Device object was null.");
        }

        // 1. System / Boot Drive Check by Letter
        string normalizedLetter = DeviceInfo.NormalizeDriveLetter(device.DriveLetter);
        if (!string.IsNullOrWhiteSpace(normalizedLetter))
        {
            if (string.Equals(normalizedLetter, SystemDriveLetter, StringComparison.OrdinalIgnoreCase) ||
                normalizedLetter.StartsWith("C:", StringComparison.OrdinalIgnoreCase))
            {
                var result = SafetyValidationResult.Unsafe(
                    DeviceSafetyStatus.ProtectedSystem,
                    "Protegido: Unidad del sistema de Windows (C:)",
                    $"Drive letter '{device.DriveLetter}' matches Windows system drive.");
                _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
                return result;
            }
        }

        // 2. IsBoot Flag
        if (device.IsBoot)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.ProtectedBoot,
                "Protegido: Disco de arranque del sistema",
                "Device has IsBoot=true flag in Windows Storage Management.");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 3. IsSystem Flag
        if (device.IsSystem)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.ProtectedSystem,
                "Protegido: Partición o disco del sistema operativo",
                "Device has IsSystem=true flag.");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 4. Physical Disk 0 Protection
        // In nearly all Windows installations, Disk 0 contains the primary OS / EFI / Recovery partitions.
        // Even if partitioned, Disk 0 must never be formatted as an SD card.
        if (device.PhysicalDiskNumber == 0)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.ProtectedInternal,
                "Protegido: Disco físico principal 0",
                "Physical disk index is 0 (primary OS drive).");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 5. BusType Verification
        // Removable cards must be on USB, SD, MMC or SBP bus.
        // Internal buses (SATA, NVMe, SAS, RAID, ATAPI, SCSI, FileBackedVirtual) are strictly FORBIDDEN.
        string bus = (device.BusType ?? string.Empty).Trim().ToUpperInvariant();
        bool isAllowedBus = bus.Contains("USB") || bus.Contains("SD") || bus.Contains("MMC") || bus.Contains("SBP");

        if (!isAllowedBus)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.ProtectedInternal,
                $"Protegido: Bus interno ({device.BusType})",
                $"BusType '{device.BusType}' is not an authorized removable bus (USB/SD/MMC).");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 6. MediaType / Removable Flag Check
        // SD/microSD cards in USB card readers report MediaType = 'Removable Media' or IsRemovable = true.
        // Fixed internal SSDs report 'Fixed hard disk media'.
        string media = (device.MediaType ?? string.Empty).Trim().ToUpperInvariant();
        bool isRemovableMedia = media.Contains("REMOVABLE") || device.IsRemovable;

        // 7. USB Hard Drive / External SSD Scrutiny
        // A USB drive might be an external SSD (e.g. Samsung T7, SanDisk Extreme Portable SSD).
        // If it's a fixed disk on USB, or model contains SSD/HDD keywords, do NOT treat as removable card!
        string modelUpper = (device.Model ?? string.Empty).ToUpperInvariant();
        bool hasFixedDiskKeywords = ExternalFixedDriveKeywords.Any(k => modelUpper.Contains(k));

        if (!isRemovableMedia || media.Contains("FIXED") || hasFixedDiskKeywords)
        {
            // If capacity is also greater than 2TB, it's definitely a large external HDD/backup drive
            long twoTb = 2199023255552L; // 2 TiB
            if (device.CapacityBytes > twoTb || hasFixedDiskKeywords || media.Contains("FIXED"))
            {
                var result = SafetyValidationResult.Unsafe(
                    DeviceSafetyStatus.RequiresReview,
                    "Requiere revisión: Disco USB externo (SSD/HDD)",
                    $"Device model '{device.Model}' or media type '{device.MediaType}' indicates fixed external SSD/HDD.");
                _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
                return result;
            }
        }

        // 8. Offline or Read-Only Disks
        if (device.IsOffline)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.Unsafe,
                "No disponible: Disco desconectado u offline",
                "Device is offline in Windows subsystem.");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 9. Hardware Write Protection
        if (device.IsWriteProtected || device.IsReadOnly)
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.WriteProtected,
                "🔒 Protegida contra escritura",
                "Device reports hardware or software write-protection lock.");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // 10. Empty Reader Slot
        if (device.IsEmptyReaderSlot || device.CapacityBytes <= 0)
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.EmptySlot,
                "Sin tarjeta insertada",
                "Card reader slot contains no media.");
        }

        // 11. Mounted Drive Letter Requirement (RAW / unallocated disk without drive letter)
        if (string.IsNullOrEmpty(normalizedLetter))
        {
            var result = SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.RequiresReview,
                "Requiere asignar letra de unidad",
                "Removable disk has no mounted Windows drive letter.");
            _logger.SafetyAudit(device.DeviceId, device.DriveLetter, false, result.TechnicalReason);
            return result;
        }

        // Passed all multi-layered safety gates!
        var safeResult = SafetyValidationResult.Safe("Lista para formatear");
        _logger.SafetyAudit(device.DeviceId, normalizedLetter, true, "All safety gates passed.");
        return safeResult;
    }

    public SafetyValidationResult RevalidateBeforeFormat(DeviceInfo currentDevice, DeviceInfo originalSnapshot)
    {
        if (currentDevice == null || originalSnapshot == null)
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.DeviceChanged,
                "Dispositivo no encontrado",
                "Null reference during pre-format revalidation.");
        }

        // 1. Full safety evaluation on current physical device state
        var eval = EvaluateDevice(currentDevice);
        if (!eval.IsSafe)
        {
            return eval;
        }

        // 2. Verify physical identity match
        if (currentDevice.PhysicalDiskNumber != originalSnapshot.PhysicalDiskNumber && originalSnapshot.PhysicalDiskNumber != -1)
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.DeviceChanged,
                "Dispositivo cambiado — operación cancelada",
                $"Physical disk number mismatch (Expected: {originalSnapshot.PhysicalDiskNumber}, Found: {currentDevice.PhysicalDiskNumber})");
        }

        // 3. Verify capacity match (tolerance: must match exact byte count)
        if (currentDevice.CapacityBytes != originalSnapshot.CapacityBytes)
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.DeviceChanged,
                "Dispositivo cambiado — operación cancelada",
                $"Capacity mismatch (Original: {originalSnapshot.CapacityBytes}, Current: {currentDevice.CapacityBytes})");
        }

        // 4. Verify drive letter
        if (!string.Equals(
                DeviceInfo.NormalizeDriveLetter(currentDevice.DriveLetter),
                DeviceInfo.NormalizeDriveLetter(originalSnapshot.DriveLetter),
                StringComparison.OrdinalIgnoreCase))
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.DeviceChanged,
                "Dispositivo cambiado — operación cancelada",
                $"Drive letter changed from '{originalSnapshot.DriveLetter}' to '{currentDevice.DriveLetter}'");
        }

        // 5. Verify serial number if available
        if (!string.IsNullOrWhiteSpace(originalSnapshot.SerialNumber) &&
            !string.IsNullOrWhiteSpace(currentDevice.SerialNumber) &&
            !string.Equals(currentDevice.SerialNumber, originalSnapshot.SerialNumber, StringComparison.OrdinalIgnoreCase))
        {
            return SafetyValidationResult.Unsafe(
                DeviceSafetyStatus.DeviceChanged,
                "Dispositivo cambiado — operación cancelada",
                $"Serial number mismatch (Original: {originalSnapshot.SerialNumber}, Current: {currentDevice.SerialNumber})");
        }

        return SafetyValidationResult.Safe("Revalidación correcta");
    }
}
