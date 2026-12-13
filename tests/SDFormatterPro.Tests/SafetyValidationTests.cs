using System;
using SDFormatterPro.Models;
using SDFormatterPro.Services;
using Xunit;

namespace SDFormatterPro.Tests;

public class MockLoggingService : ILoggingService
{
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception? ex = null) { }
    public void SafetyAudit(string deviceId, string driveLetter, bool isSafe, string reason) { }
    public string GetLogFilePath() => "mock.log";
}

public class SafetyValidationTests
{
    private readonly SafetyValidationService _safetyService;

    public SafetyValidationTests()
    {
        _safetyService = new SafetyValidationService(new MockLoggingService());
    }

    [Fact]
    public void WindowsSystemDrive_C_MustBeProtected()
    {
        var device = new DeviceInfo
        {
            DriveLetter = "C:",
            IsBoot = true,
            IsSystem = true,
            BusType = "NVMe",
            MediaType = "Fixed hard disk media",
            PhysicalDiskNumber = 0,
            Model = "Samsung 980 PRO 1TB",
            CapacityBytes = 1000204886016L
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.ProtectedSystem, result.SafetyStatus);
        Assert.False(_safetyService.IsSafeFormattingTarget(device));
    }

    [Fact]
    public void InternalHDD_DriveD_MustBeProtected()
    {
        var device = new DeviceInfo
        {
            DriveLetter = "D:",
            IsBoot = false,
            IsSystem = false,
            BusType = "SATA",
            MediaType = "Fixed hard disk media",
            PhysicalDiskNumber = 1,
            Model = "Seagate Barracuda 4TB",
            CapacityBytes = 4000787030016L
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.ProtectedInternal, result.SafetyStatus);
        Assert.Contains("Bus interno", result.UserMessage);
    }

    [Fact]
    public void ExternalUsbSSD_MustRequireReview_AndNotBeAutoAllowed()
    {
        var device = new DeviceInfo
        {
            DriveLetter = "E:",
            IsBoot = false,
            IsSystem = false,
            BusType = "USB",
            MediaType = "Fixed hard disk media",
            PhysicalDiskNumber = 2,
            Model = "Samsung PSSD T7 Shield 2TB",
            CapacityBytes = 2000398934016L
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.RequiresReview, result.SafetyStatus);
        Assert.Contains("Requiere revisión", result.UserMessage);
    }

    [Fact]
    public void UsbSdCardReader_WithSafeCard_MustBeAllowed()
    {
        var device = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = "E:",
            IsBoot = false,
            IsSystem = false,
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true,
            PhysicalDiskNumber = 3,
            Model = "Generic SD/MMC USB Device",
            CapacityBytes = 67108864000L, // 64 GB
            CapacityFormatted = "64 GB",
            CurrentFileSystem = "exFAT"
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.True(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.SafeRemovable, result.SafetyStatus);
        Assert.True(_safetyService.IsSafeFormattingTarget(device));
    }

    [Fact]
    public void MicroSdReader_WithSafeCard_MustBeAllowed()
    {
        var device = new DeviceInfo
        {
            PortNumber = 2,
            DriveLetter = "F:",
            IsBoot = false,
            IsSystem = false,
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true,
            PhysicalDiskNumber = 4,
            Model = "Realtek USB 2.0 Card Reader",
            CapacityBytes = 134217728000L, // 128 GB
            CapacityFormatted = "128 GB",
            CurrentFileSystem = "exFAT"
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.True(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.SafeRemovable, result.SafetyStatus);
    }

    [Fact]
    public void WriteProtectedCard_MustBeBlocked()
    {
        var device = new DeviceInfo
        {
            PortNumber = 3,
            DriveLetter = "G:",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true,
            PhysicalDiskNumber = 5,
            Model = "SanDisk Extreme SDXC",
            IsWriteProtected = true,
            CapacityBytes = 67108864000L
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.WriteProtected, result.SafetyStatus);
        Assert.Contains("Protegida contra escritura", result.UserMessage);
    }

    [Fact]
    public void EmptyCardReaderSlot_MustBeIdentifiedAsEmpty()
    {
        var device = new DeviceInfo
        {
            PortNumber = 4,
            DriveLetter = "H:",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true,
            IsEmptyReaderSlot = true,
            CapacityBytes = 0
        };

        var result = _safetyService.EvaluateDevice(device);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.EmptySlot, result.SafetyStatus);
    }

    [Fact]
    public void RevalidationBeforeFormat_DetectsPhysicalSwap_AndCancels()
    {
        var originalSnapshot = new DeviceInfo
        {
            DriveLetter = "E:",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108864000L, // 64 GB
            SerialNumber = "SN123456",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true
        };

        // User hot-swapped card to 128GB card in the same USB slot
        var currentDevice = new DeviceInfo
        {
            DriveLetter = "E:",
            PhysicalDiskNumber = 2,
            CapacityBytes = 134217728000L, // 128 GB
            SerialNumber = "SN999999",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true
        };

        var revalResult = _safetyService.RevalidateBeforeFormat(currentDevice, originalSnapshot);

        Assert.False(revalResult.IsSafe);
        Assert.Equal(DeviceSafetyStatus.DeviceChanged, revalResult.SafetyStatus);
        Assert.Contains("Dispositivo cambiado", revalResult.UserMessage);
    }

    [Fact]
    public void RevalidationBeforeFormat_WithMatchingDevice_Passes()
    {
        var originalSnapshot = new DeviceInfo
        {
            DriveLetter = "E:",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108864000L,
            SerialNumber = "SN123456",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true
        };

        var currentDevice = new DeviceInfo
        {
            DriveLetter = "E:",
            PhysicalDiskNumber = 2,
            CapacityBytes = 67108864000L,
            SerialNumber = "SN123456",
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true
        };

        var revalResult = _safetyService.RevalidateBeforeFormat(currentDevice, originalSnapshot);

        Assert.True(revalResult.IsSafe);
    }

    [Theory]
    [InlineData("e", "E:")]
    [InlineData("E:", "E:")]
    [InlineData("E:\\", "E:")]
    [InlineData("E::", "E:")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void NormalizeDriveLetter_AlwaysProducesCanonicalFormat(string input, string expected)
    {
        Assert.Equal(expected, DeviceInfo.NormalizeDriveLetter(input));
    }

    [Fact]
    public void RemovableCardWithoutAssignedDriveLetter_RequiresReview_AndCannotAutoFormat()
    {
        var rawCard = new DeviceInfo
        {
            PortNumber = 1,
            DriveLetter = string.Empty,
            BusType = "USB",
            MediaType = "Removable Media",
            IsRemovable = true,
            PhysicalDiskNumber = 3,
            CapacityBytes = 67108864000L
        };

        var result = _safetyService.EvaluateDevice(rawCard);

        Assert.False(result.IsSafe);
        Assert.Equal(DeviceSafetyStatus.RequiresReview, result.SafetyStatus);
        Assert.Contains("letra", result.UserMessage, StringComparison.OrdinalIgnoreCase);
    }
}
