using System;
using System.Windows.Media;
using SDFormatterPro.Models;

namespace SDFormatterPro.ViewModels;

public class DeviceCardViewModel : ViewModelBase
{
    private readonly DeviceInfo _device;
    private bool _isSelected;
    private FormatJobStatus _jobStatus = FormatJobStatus.Idle;
    private double _progressPercentage;
    private string _progressStepMessage = string.Empty;

    public DeviceInfo Device => _device;

    public DeviceCardViewModel(DeviceInfo device)
    {
        _device = device;
        // Default to selected ONLY if device is confirmed safe to format and not write-protected
        _isSelected = device.IsSafeToFormat && !device.IsWriteProtected && !device.IsEmptyReaderSlot;
        _progressStepMessage = device.SafetyMessage;
    }

    public int PortNumber => _device.PortNumber;
    public string PortLabel => $"Puerto {_device.PortNumber}";
    public string DriveLetter => string.IsNullOrEmpty(_device.DriveLetter) ? "(Sin letra)" : _device.DriveLetter;
    public string VolumeLabel => string.IsNullOrEmpty(_device.VolumeLabel) ? "(Sin etiqueta)" : _device.VolumeLabel;
    public string Capacity => _device.CapacityFormatted;
    public string FileSystem => _device.CurrentFileSystem;
    public string Model => string.IsNullOrEmpty(_device.Model) ? "Almacenamiento Flash" : _device.Model;
    public DeviceType DetectedType => _device.DetectedType;
    public bool IsSafeToFormat => _device.IsSafeToFormat;
    public bool IsWriteProtected => _device.IsWriteProtected;
    public bool IsEmptySlot => _device.IsEmptyReaderSlot;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            // CRITICAL SAFETY CONSTRAINT:
            // Never allow selecting protected or unsafe devices under any circumstance!
            if (value && !_device.IsSafeToFormat)
            {
                return;
            }
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(CardBorderBrush));
                OnPropertyChanged(nameof(CardBackgroundBrush));
            }
        }
    }

    public FormatJobStatus JobStatus
    {
        get => _jobStatus;
        set
        {
            if (SetProperty(ref _jobStatus, value))
            {
                OnPropertyChanged(nameof(IsFormattingActive));
                OnPropertyChanged(nameof(StatusDisplayMessage));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(StatusBackgroundBrush));
                OnPropertyChanged(nameof(CardBorderBrush));
            }
        }
    }

    public bool IsFormattingActive =>
        _jobStatus == FormatJobStatus.Queued ||
        _jobStatus == FormatJobStatus.Preparing ||
        _jobStatus == FormatJobStatus.Formatting ||
        _jobStatus == FormatJobStatus.Verifying;

    public double ProgressPercentage
    {
        get => _progressPercentage;
        set => SetProperty(ref _progressPercentage, value);
    }

    public string ProgressStepMessage
    {
        get => _progressStepMessage;
        set
        {
            if (SetProperty(ref _progressStepMessage, value))
            {
                OnPropertyChanged(nameof(StatusDisplayMessage));
            }
        }
    }

    public string StatusDisplayMessage
    {
        get
        {
            if (IsFormattingActive || _jobStatus == FormatJobStatus.Completed || _jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected)
            {
                return string.IsNullOrEmpty(_progressStepMessage) ? _jobStatus.ToString() : _progressStepMessage;
            }

            return _device.SafetyMessage;
        }
    }

    public Brush StatusBrush
    {
        get
        {
            if (_jobStatus == FormatJobStatus.Completed) return Brushes.ForestGreen;
            if (_jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected) return Brushes.Crimson;
            if (IsFormattingActive) return (Brush)new BrushConverter().ConvertFrom("#2563eb")!;

            return _device.SafetyStatus switch
            {
                DeviceSafetyStatus.SafeRemovable => (Brush)new BrushConverter().ConvertFrom("#10b981")!, // Emerald green
                DeviceSafetyStatus.WriteProtected => (Brush)new BrushConverter().ConvertFrom("#f59e0b")!, // Amber
                DeviceSafetyStatus.RequiresReview => (Brush)new BrushConverter().ConvertFrom("#f59e0b")!,
                DeviceSafetyStatus.EmptySlot => Brushes.DarkGray,
                _ => (Brush)new BrushConverter().ConvertFrom("#ef4444")! // Red for protected/unsafe
            };
        }
    }

    public Brush StatusBackgroundBrush
    {
        get
        {
            if (_jobStatus == FormatJobStatus.Completed) return (Brush)new BrushConverter().ConvertFrom("#ecfdf5")!;
            if (_jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected) return (Brush)new BrushConverter().ConvertFrom("#fef2f2")!;
            if (IsFormattingActive) return (Brush)new BrushConverter().ConvertFrom("#eff6ff")!;

            return _device.SafetyStatus switch
            {
                DeviceSafetyStatus.SafeRemovable => (Brush)new BrushConverter().ConvertFrom("#ecfdf5")!,
                DeviceSafetyStatus.WriteProtected => (Brush)new BrushConverter().ConvertFrom("#fffbeb")!,
                DeviceSafetyStatus.RequiresReview => (Brush)new BrushConverter().ConvertFrom("#fffbeb")!,
                DeviceSafetyStatus.EmptySlot => (Brush)new BrushConverter().ConvertFrom("#f8fafc")!,
                _ => (Brush)new BrushConverter().ConvertFrom("#fef2f2")!
            };
        }
    }

    public Brush CardBorderBrush
    {
        get
        {
            if (IsFormattingActive) return (Brush)new BrushConverter().ConvertFrom("#2563eb")!;
            if (_jobStatus == FormatJobStatus.Completed) return (Brush)new BrushConverter().ConvertFrom("#10b981")!;
            if (_jobStatus == FormatJobStatus.Failed) return (Brush)new BrushConverter().ConvertFrom("#ef4444")!;
            if (_isSelected) return (Brush)new BrushConverter().ConvertFrom("#2563eb")!;

            return (Brush)new BrushConverter().ConvertFrom("#e2e8f0")!; // Slate light border
        }
    }

    public Brush CardBackgroundBrush
    {
        get
        {
            if (_isSelected) return (Brush)new BrushConverter().ConvertFrom("#ffffff")!;
            if (!_device.IsSafeToFormat) return (Brush)new BrushConverter().ConvertFrom("#f8fafc")!;
            return Brushes.White;
        }
    }
}
