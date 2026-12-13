using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SDFormatterPro.Models;
using SDFormatterPro.Services;
using SDFormatterPro.ViewModels;
using Xunit;

namespace SDFormatterPro.Tests;

public class MockHistoryService : IHistoryService
{
    public List<HistoryEntry> Entries { get; } = new();
    public IReadOnlyList<HistoryEntry> GetHistory() => Entries;
    public void AddEntry(HistoryEntry entry) => Entries.Add(entry);
    public void Clear() => Entries.Clear();
}

public class MockDeviceDetectionService : IDeviceDetectionService
{
    public List<DeviceInfo> Devices { get; set; } = new();
    public event EventHandler? DevicesRefreshed;

    public IReadOnlyList<DeviceInfo> GetDetectedDevices() => Devices;
    public IReadOnlyList<DeviceInfo> GetSafeRemovableDevices() => Devices.Where(d => d.IsSafeToFormat).ToList();
    public DeviceInfo? GetDeviceByDriveLetter(string driveLetter) =>
        Devices.FirstOrDefault(d => string.Equals(d.DriveLetter.TrimEnd('\\'), driveLetter.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    public DeviceInfo? GetDeviceByPhysicalDiskNumber(int diskNumber) =>
        Devices.FirstOrDefault(d => d.PhysicalDiskNumber == diskNumber);

    public Task<IReadOnlyList<DeviceInfo>> RefreshDevicesAsync()
    {
        DevicesRefreshed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult<IReadOnlyList<DeviceInfo>>(Devices);
    }
}

public class SelectionAndFormattingTests
{
    private readonly SafetyValidationService _safetyService;
    private readonly MockLoggingService _loggingService;
    private readonly MockHistoryService _historyService;
    private readonly MockDeviceDetectionService _deviceDetector;

    public SelectionAndFormattingTests()
    {
        _loggingService = new MockLoggingService();
        _safetyService = new SafetyValidationService(_loggingService);
        _historyService = new MockHistoryService();
        _deviceDetector = new MockDeviceDetectionService();
    }

    [Fact]
    public void DeviceCardViewModel_CannotBeSelected_IfDeviceIsNotSafe()
    {
        var internalSsd = new DeviceInfo
        {
            DriveLetter = "C:",
            IsBoot = true,
            IsSystem = true,
            BusType = "NVMe",
            PhysicalDiskNumber = 0,
            IsSafeToFormat = false,
            SafetyStatus = DeviceSafetyStatus.ProtectedSystem
        };

        var cardVm = new DeviceCardViewModel(internalSsd);

        // Try setting IsSelected to true
        cardVm.IsSelected = true;

        // Must remain FALSE!
        Assert.False(cardVm.IsSelected);
    }

    [Fact]
    public void DeviceCardViewModel_AllowsSelection_IfDeviceIsSafe()
    {
        var safeSd = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 2,
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable
        };

        var cardVm = new DeviceCardViewModel(safeSd);

        cardVm.IsSelected = true;
        Assert.True(cardVm.IsSelected);

        cardVm.IsSelected = false;
        Assert.False(cardVm.IsSelected);
    }

    [Fact]
    public void AutoFileSystemResolution_CorrectlyResolvesForCapacity()
    {
        var options = new FormatOptions { FileSystem = TargetFileSystem.Auto };

        long sixteenGb = 17179869184L; // 16 GB SDHC
        long sixtyFourGb = 68719476736L; // 64 GB SDXC

        Assert.Equal("FAT32", options.ResolveFileSystemForCapacity(sixteenGb));
        Assert.Equal("exFAT", options.ResolveFileSystemForCapacity(sixtyFourGb));
    }

    [Fact]
    public async Task FormattingService_DryRun_SimulatesFormattingAndRecordsHistory()
    {
        var formattingService = new FormattingService(_safetyService, _deviceDetector, _loggingService, _historyService);

        var safeSd = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108864000L,
            CapacityFormatted = "64 GB",
            CurrentFileSystem = "FAT32",
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable
        };

        _deviceDetector.Devices.Add(safeSd);

        var options = new FormatOptions
        {
            FileSystem = TargetFileSystem.exFAT,
            VolumeLabel = "TEST_SD",
            IsDryRun = true,
            VerifyAfterFormat = true
        };

        var progressList = new List<FormatProgressInfo>();
        var progress = new Progress<FormatProgressInfo>(p => progressList.Add(p));

        var result = await formattingService.FormatDeviceAsync(safeSd, options, progress, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("exFAT", result.NewFileSystem);
        Assert.Equal("TEST_SD", result.NewVolumeLabel);

        // Verify history was recorded
        Assert.Single(_historyService.Entries);
        var entry = _historyService.Entries[0];
        Assert.True(entry.Success);
        Assert.True(entry.IsDryRun);
        Assert.Equal("E:", entry.DriveLetter);
        Assert.Equal("exFAT", entry.NewFileSystem);
    }

    [Fact]
    public async Task FormattingService_RejectsSystemDrive_IfAccidentallyPassed()
    {
        var formattingService = new FormattingService(_safetyService, _deviceDetector, _loggingService, _historyService);

        var systemDrive = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "C:",
            IsBoot = true,
            IsSystem = true,
            BusType = "NVMe",
            PhysicalDiskNumber = 0,
            CapacityBytes = 1000204886016L,
            CapacityFormatted = "1 TB",
            IsSafeToFormat = false,
            SafetyStatus = DeviceSafetyStatus.ProtectedSystem
        };

        _deviceDetector.Devices.Add(systemDrive);

        var options = new FormatOptions
        {
            FileSystem = TargetFileSystem.exFAT,
            IsDryRun = false
        };

        var progress = new Progress<FormatProgressInfo>();

        var result = await formattingService.FormatDeviceAsync(systemDrive, options, progress, CancellationToken.None);

        // MUST FAIL!
        Assert.False(result.Success);
        Assert.Contains("Protegido", result.ErrorMessage);
    }

    [Fact]
    public async Task FormattingService_DetectsDisconnectedDevice_BeforeStart()
    {
        var formattingService = new FormattingService(_safetyService, _deviceDetector, _loggingService, _historyService);

        var device = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "Z:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 3,
            CapacityBytes = 67108864000L,
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable
        };

        // Device detector does NOT have Z: (it was unplugged!)
        _deviceDetector.Devices.Clear();

        var options = new FormatOptions
        {
            FileSystem = TargetFileSystem.exFAT,
            IsDryRun = false
        };

        var progress = new Progress<FormatProgressInfo>();

        var result = await formattingService.FormatDeviceAsync(device, options, progress, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("desconectado", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DeviceCardViewModel_CompletedState_PersistsAcrossDeviceSnapshotRefresh()
    {
        var initialSd = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108864000L,
            CapacityFormatted = "62.5 GB",
            CurrentFileSystem = "FAT32",
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable,
            SafetyMessage = "Lista para formatear"
        };

        var cardVm = new DeviceCardViewModel(initialSd);
        Assert.Equal("Lista para formatear", cardVm.StatusDisplayMessage);

        // Mark completed after formatting to exFAT
        cardVm.MarkCompleted("exFAT", "SD_CARD", isDryRun: false);
        Assert.Equal(FormatJobStatus.Completed, cardVm.JobStatus);
        Assert.Equal("✓ Formateada", cardVm.StatusDisplayMessage);
        Assert.Equal("exFAT", cardVm.FileSystem);
        Assert.False(cardVm.IsSelected);

        // Simulate 3-second auto-refresh returning a fresh DeviceInfo snapshot with "Lista para formatear"
        var refreshedSnapshot = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108000000L, // minor volume size difference
            CapacityFormatted = "62.5 GB",
            CurrentFileSystem = "exFAT",
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable,
            SafetyMessage = "Lista para formatear"
        };

        Assert.Equal(initialSd.GetHardwareKey(), refreshedSnapshot.GetHardwareKey());

        cardVm.UpdateDeviceSnapshot(refreshedSnapshot);

        // Status MUST remain Completed ("✓ Formateada") and NOT revert to "Lista para formatear"
        Assert.Equal(FormatJobStatus.Completed, cardVm.JobStatus);
        Assert.Equal("✓ Formateada", cardVm.StatusDisplayMessage);
        Assert.False(cardVm.IsSelected);
    }

    [Fact]
    public void SanitizeVolumeLabel_StripsUnsafeChars_EnforcesLength_AndAutoNumbersBatch()
    {
        // Strips quotes and command characters, enforces 11-char FAT32 limit
        string cleanedFat32 = FormatOptions.SanitizeVolumeLabel("FOTOS'26\"; calc", "FAT32");
        Assert.Equal("FOTOS26_cal", cleanedFat32);
        Assert.True(cleanedFat32.Length <= 11);

        // Auto-numbering truncates prefix cleanly so total stays <= 11 chars on FAT32
        string numberedFat32 = FormatOptions.SanitizeVolumeLabel("VACACIONES_VERANO", "FAT32", sequenceNumber: 4);
        Assert.Equal("VACACION_04", numberedFat32);
        Assert.Equal(11, numberedFat32.Length);

        // exFAT allows up to 15 chars
        string numberedExFat = FormatOptions.SanitizeVolumeLabel("CAMARA_EVENTO", "exFAT", sequenceNumber: 12);
        Assert.Equal("CAMARA_EVENT_12", numberedExFat);
        Assert.True(numberedExFat.Length <= 15);
    }

    [Fact]
    public async Task FormattingService_RejectsManualFat32_WhenCardExceeds32Gb()
    {
        var formattingService = new FormattingService(_safetyService, _deviceDetector, _loggingService, _historyService);

        var largeSdxc = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 2,
            CapacityBytes = 68719476736L, // 64 GiB
            CapacityFormatted = "64 GB",
            CurrentFileSystem = "exFAT",
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable
        };

        _deviceDetector.Devices.Add(largeSdxc);

        var options = new FormatOptions
        {
            FileSystem = TargetFileSystem.FAT32,
            IsDryRun = true
        };

        var result = await formattingService.FormatDeviceAsync(largeSdxc, options, new Progress<FormatProgressInfo>(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("32 GB", result.ErrorMessage);
    }

    [Fact]
    public async Task FormattingService_DryRun_SupportsAutoNumberedLabel_AndSafeEjectState()
    {
        var formattingService = new FormattingService(_safetyService, _deviceDetector, _loggingService, _historyService);

        var safeSd = new DeviceInfo
        {
            PortNumber = 3,
            DriveLetter = "G:",
            IsRemovable = true,
            BusType = "USB",
            PhysicalDiskNumber = 4,
            CapacityBytes = 68719476736L,
            CapacityFormatted = "64 GB",
            CurrentFileSystem = "exFAT",
            IsSafeToFormat = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable
        };

        _deviceDetector.Devices.Add(safeSd);

        var options = new FormatOptions
        {
            FileSystem = TargetFileSystem.Auto,
            VolumeLabel = "BODA",
            AutoNumberLabels = true,
            EjectAfterFormat = true,
            IsDryRun = true
        };

        var result = await formattingService.FormatDeviceAsync(
            safeSd,
            options,
            new Progress<FormatProgressInfo>(),
            CancellationToken.None,
            batchSequenceNumber: 3);

        Assert.True(result.Success);
        Assert.Equal("exFAT", result.NewFileSystem);
        Assert.Equal("BODA_03", result.NewVolumeLabel);
        Assert.True(result.WasEjected);
    }
}
