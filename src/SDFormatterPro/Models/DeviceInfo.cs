using System;

namespace SDFormatterPro.Models;

public class DeviceInfo
{
    public int PortNumber { get; set; } = 1;
    public string DriveLetter { get; set; } = string.Empty; // e.g. "E:"
    public string VolumeLabel { get; set; } = string.Empty;
    public int PhysicalDiskNumber { get; set; } = -1;
    public string DeviceId { get; set; } = string.Empty; // e.g. \\.\PHYSICALDRIVE2
    public string DeviceInstanceId { get; set; } = string.Empty; // PnP Device ID
    public string Model { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public long CapacityBytes { get; set; }
    public string CapacityFormatted { get; set; } = "0 GB";
    public string CurrentFileSystem { get; set; } = "Desconocido";
    public string BusType { get; set; } = "USB"; // USB, SD, MMC, SATA, NVMe, etc.
    public string MediaType { get; set; } = "Removable Media";
    public string PartitionStyle { get; set; } = "MBR";
    public bool IsRemovable { get; set; } = true;
    public bool IsBoot { get; set; }
    public bool IsSystem { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsWriteProtected { get; set; }
    public bool IsOffline { get; set; }
    public bool IsEmptyReaderSlot { get; set; }

    public DeviceType DetectedType { get; set; } = DeviceType.SdCard;
    public DeviceSafetyStatus SafetyStatus { get; set; } = DeviceSafetyStatus.SafeRemovable;
    public string SafetyMessage { get; set; } = "Lista para formatear";
    public bool IsSafeToFormat { get; set; } = true;

    // Stable snapshot key to detect if media was hot-swapped
    public string GetFingerprint()
    {
        return $"{PhysicalDiskNumber}|{CapacityBytes}|{DriveLetter}|{SerialNumber}|{Model}".Trim();
    }

    // Hardware identity key invariant to filesystem formatting overhead changes
    public string GetHardwareKey()
    {
        long halfGigBucket = CapacityBytes > 0
            ? (long)Math.Round(CapacityBytes / (512.0 * 1024 * 1024))
            : 0;
        string cleanDrive = DriveLetter.TrimEnd('\\').ToUpperInvariant();
        return $"{PhysicalDiskNumber}|{cleanDrive}|{halfGigBucket}|{SerialNumber}|{Model}".Trim();
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 GB";
        double giga = (double)bytes / (1024 * 1024 * 1024);
        if (giga >= 1.0)
        {
            return $"{giga:0.#} GB";
        }
        double mega = (double)bytes / (1024 * 1024);
        return $"{mega:0.#} MB";
    }
}
