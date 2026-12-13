using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using SDFormatterPro.Models;

namespace SDFormatterPro.Services;

public interface IDeviceDetectionService
{
    event EventHandler? DevicesRefreshed;
    IReadOnlyList<DeviceInfo> GetDetectedDevices();
    IReadOnlyList<DeviceInfo> GetSafeRemovableDevices();
    Task<IReadOnlyList<DeviceInfo>> RefreshDevicesAsync();
    DeviceInfo? GetDeviceByDriveLetter(string driveLetter);
    DeviceInfo? GetDeviceByPhysicalDiskNumber(int diskNumber);
}

public class DeviceDetectionService : IDeviceDetectionService
{
    private readonly ISafetyValidationService _safetyValidator;
    private readonly ILoggingService _logger;
    private readonly List<DeviceInfo> _detectedDevices = new();
    private readonly object _lockObj = new();

    public event EventHandler? DevicesRefreshed;

    public DeviceDetectionService(ISafetyValidationService safetyValidator, ILoggingService logger)
    {
        _safetyValidator = safetyValidator;
        _logger = logger;
    }

    public IReadOnlyList<DeviceInfo> GetDetectedDevices()
    {
        lock (_lockObj)
        {
            return _detectedDevices.ToList();
        }
    }

    public IReadOnlyList<DeviceInfo> GetSafeRemovableDevices()
    {
        lock (_lockObj)
        {
            return _detectedDevices.Where(d => d.IsSafeToFormat).ToList();
        }
    }

    public DeviceInfo? GetDeviceByDriveLetter(string driveLetter)
    {
        lock (_lockObj)
        {
            string target = DeviceInfo.NormalizeDriveLetter(driveLetter);
            if (string.IsNullOrEmpty(target)) return null;
            return _detectedDevices.FirstOrDefault(d =>
                string.Equals(DeviceInfo.NormalizeDriveLetter(d.DriveLetter), target, StringComparison.OrdinalIgnoreCase));
        }
    }

    public DeviceInfo? GetDeviceByPhysicalDiskNumber(int diskNumber)
    {
        lock (_lockObj)
        {
            return _detectedDevices.FirstOrDefault(d => d.PhysicalDiskNumber == diskNumber);
        }
    }

    public async Task<IReadOnlyList<DeviceInfo>> RefreshDevicesAsync()
    {
        return await Task.Run(() =>
        {
            var detected = ScanStorageDevices();
            lock (_lockObj)
            {
                _detectedDevices.Clear();
                _detectedDevices.AddRange(detected);
            }

            _logger.Info($"Storage scan complete. Total detected: {detected.Count}, Safe for formatting: {detected.Count(d => d.IsSafeToFormat)}");
            DevicesRefreshed?.Invoke(this, EventArgs.Empty);
            return detected;
        });
    }

    private List<DeviceInfo> ScanStorageDevices()
    {
        var resultList = new List<DeviceInfo>();
        int portCounter = 1;

        try
        {
            // 1. First gather all logical drives via DriveInfo
            var logicalDrives = DriveInfo.GetDrives();
            var logicalDriveDict = new Dictionary<string, DriveInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in logicalDrives)
            {
                string key = DeviceInfo.NormalizeDriveLetter(d.Name);
                if (!string.IsNullOrEmpty(key))
                {
                    logicalDriveDict[key] = d;
                }
            }

            // 2. Query WMI Win32_DiskDrive for detailed physical disk properties
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive");
            using var diskDrives = searcher.Get();

            foreach (ManagementObject disk in diskDrives)
            {
                try
                {
                    string deviceId = disk["DeviceID"]?.ToString() ?? string.Empty; // e.g. \\.\PHYSICALDRIVE1
                    int diskIndex = Convert.ToInt32(disk["Index"] ?? -1);
                    string model = disk["Model"]?.ToString() ?? "Almacenamiento USB";
                    string interfaceType = disk["InterfaceType"]?.ToString() ?? "USB";
                    string mediaType = disk["MediaType"]?.ToString() ?? "Removable Media";
                    string pnpId = disk["PNPDeviceID"]?.ToString() ?? string.Empty;
                    string serial = disk["SerialNumber"]?.ToString()?.Trim() ?? string.Empty;
                    long diskSize = Convert.ToInt64(disk["Size"] ?? 0L);

                    // Check capabilities for write-protect / removable
                    bool isRemovable = false;
                    bool isWriteProtected = false;

                    if (disk["Capabilities"] is ushort[] caps)
                    {
                        // 7 = Supports Removable Media, 3 = Read Only
                        if (caps.Contains((ushort)7)) isRemovable = true;
                        if (caps.Contains((ushort)3)) isWriteProtected = true;
                    }

                    if (mediaType.Contains("Removable", StringComparison.OrdinalIgnoreCase))
                    {
                        isRemovable = true;
                    }

                    // 3. Find associated partitions and logical drives for this physical disk
                    var associatedDriveLetters = new List<string>();
                    string partitionQuery = $"ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='{deviceId.Replace("\\", "\\\\")}'}} WHERE AssocClass = Win32_DiskDriveToDiskPartition";

                    using (var partitionSearcher = new ManagementObjectSearcher(partitionQuery))
                    using (var partitions = partitionSearcher.Get())
                    {
                        foreach (ManagementObject partition in partitions)
                        {
                            string partitionId = partition["DeviceID"]?.ToString() ?? string.Empty;
                            string logicalQuery = $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{partitionId.Replace("\\", "\\\\")}'}} WHERE AssocClass = Win32_LogicalDiskToPartition";

                            using var logicalSearcher = new ManagementObjectSearcher(logicalQuery);
                            using var logicalDisks = logicalSearcher.Get();

                            foreach (ManagementObject logical in logicalDisks)
                            {
                                string letter = logical["DeviceID"]?.ToString() ?? string.Empty;
                                if (!string.IsNullOrEmpty(letter))
                                {
                                    associatedDriveLetters.Add(letter);
                                }
                            }
                        }
                    }

                    // If disk has logical drive letters mapped
                    if (associatedDriveLetters.Count > 0)
                    {
                        foreach (var letter in associatedDriveLetters)
                        {
                            var device = BuildDeviceInfo(
                                portCounter++,
                                letter,
                                diskIndex,
                                deviceId,
                                pnpId,
                                model,
                                serial,
                                diskSize,
                                interfaceType,
                                mediaType,
                                isRemovable,
                                isWriteProtected,
                                logicalDriveDict);

                            resultList.Add(device);
                        }
                    }
                    else
                    {
                        // Drive has no assigned drive letter or is unpartitioned / RAW
                        var device = BuildDeviceInfo(
                            portCounter++,
                            string.Empty,
                            diskIndex,
                            deviceId,
                            pnpId,
                            model,
                            serial,
                            diskSize,
                            interfaceType,
                            mediaType,
                            isRemovable,
                            isWriteProtected,
                            logicalDriveDict);

                        resultList.Add(device);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn($"Error querying WMI disk drive details: {ex.Message}");
                }
            }

            // 4. Also inspect any DriveInfo removable drives that might have been missed by WMI association
            foreach (var kvp in logicalDriveDict)
            {
                var d = kvp.Value;
                if (d.DriveType == DriveType.Removable && !resultList.Any(x => string.Equals(DeviceInfo.NormalizeDriveLetter(x.DriveLetter), kvp.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    var fallbackDevice = new DeviceInfo
                    {
                        PortNumber = portCounter++,
                        DriveLetter = kvp.Key,
                        VolumeLabel = d.IsReady ? d.VolumeLabel : string.Empty,
                        CapacityBytes = d.IsReady ? d.TotalSize : 0L,
                        CapacityFormatted = d.IsReady ? DeviceInfo.FormatBytes(d.TotalSize) : "0 GB",
                        CurrentFileSystem = d.IsReady ? d.DriveFormat : "Desconocido",
                        BusType = "USB",
                        MediaType = "Removable Media",
                        IsRemovable = true,
                        IsEmptyReaderSlot = !d.IsReady,
                        DetectedType = ClassifyDeviceType("USB SD Reader", "Removable", d.IsReady ? d.TotalSize : 0)
                    };

                    var safety = _safetyValidator.EvaluateDevice(fallbackDevice);
                    fallbackDevice.SafetyStatus = safety.SafetyStatus;
                    fallbackDevice.SafetyMessage = safety.UserMessage;
                    fallbackDevice.IsSafeToFormat = safety.IsSafe;

                    resultList.Add(fallbackDevice);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Storage device scan encountered an exception", ex);
        }

        return resultList;
    }

    private DeviceInfo BuildDeviceInfo(
        int portNumber,
        string driveLetter,
        int physicalDiskNumber,
        string deviceId,
        string pnpId,
        string model,
        string serial,
        long diskSize,
        string busType,
        string mediaType,
        bool isRemovable,
        bool isWriteProtected,
        Dictionary<string, DriveInfo> driveDict)
    {
        string cleanLetter = DeviceInfo.NormalizeDriveLetter(driveLetter);
        string volumeLabel = string.Empty;
        string fileSystem = "Desconocido";
        long capacity = diskSize;
        bool isBoot = false;
        bool isSystem = false;

        if (!string.IsNullOrEmpty(cleanLetter) && driveDict.TryGetValue(cleanLetter, out var d))
        {
            if (d.IsReady)
            {
                volumeLabel = d.VolumeLabel;
                fileSystem = d.DriveFormat;
                if (capacity <= 0) capacity = d.TotalSize;
            }

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string winRoot = DeviceInfo.NormalizeDriveLetter(Path.GetPathRoot(winDir));
            if (string.IsNullOrEmpty(winRoot)) winRoot = "C:";
            if (string.Equals(cleanLetter, winRoot, StringComparison.OrdinalIgnoreCase))
            {
                isSystem = true;
                isBoot = true;
            }
        }

        var dev = new DeviceInfo
        {
            PortNumber = portNumber,
            DriveLetter = cleanLetter,
            VolumeLabel = volumeLabel,
            PhysicalDiskNumber = physicalDiskNumber,
            DeviceId = deviceId,
            DeviceInstanceId = pnpId,
            Model = model,
            SerialNumber = serial,
            CapacityBytes = capacity,
            CapacityFormatted = DeviceInfo.FormatBytes(capacity),
            CurrentFileSystem = fileSystem,
            BusType = busType,
            MediaType = mediaType,
            IsRemovable = isRemovable,
            IsWriteProtected = isWriteProtected,
            IsBoot = isBoot,
            IsSystem = isSystem,
            DetectedType = ClassifyDeviceType(model, pnpId, capacity)
        };

        // Evaluate with safety layer
        var safety = _safetyValidator.EvaluateDevice(dev);
        dev.SafetyStatus = safety.SafetyStatus;
        dev.SafetyMessage = safety.UserMessage;
        dev.IsSafeToFormat = safety.IsSafe;

        return dev;
    }

    private static DeviceType ClassifyDeviceType(string model, string pnpId, long capacityBytes)
    {
        string combined = $"{model} {pnpId}".ToUpperInvariant();
        if (combined.Contains("MICROSD") || combined.Contains("TF CARD") || combined.Contains("MICRO SD"))
        {
            return DeviceType.MicroSdCard;
        }

        if (combined.Contains("SD") || combined.Contains("MMC") || combined.Contains("CARD") || combined.Contains("READER"))
        {
            return DeviceType.SdCard;
        }

        // Capacity heuristic: SD cards typically range up to 512GB/1TB
        return DeviceType.SdCard;
    }
}
