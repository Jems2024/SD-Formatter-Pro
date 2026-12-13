using System;
using System.Windows.Media;
using SDFormatterPro.Models;

namespace SDFormatterPro.ViewModels;

public class DeviceCardViewModel : ViewModelBase
{
    private DeviceInfo _device;
    private bool _isSelected;
    private FormatJobStatus _jobStatus = FormatJobStatus.Idle;
    private double _progressPercentage;
    private string _progressStepMessage = string.Empty;

    private static readonly Brush BrushAppleBlue = FreezeBrush("#0071E3");
    private static readonly Brush BrushAppleBlueTint = FreezeBrush("#F0F7FF");
    private static readonly Brush BrushAppleGreen = FreezeBrush("#167928");
    private static readonly Brush BrushAppleGreenBorder = FreezeBrush("#28CD41");
    private static readonly Brush BrushAppleGreenTint = FreezeBrush("#EAFBF0");
    private static readonly Brush BrushAppleAmber = FreezeBrush("#A85D00");
    private static readonly Brush BrushAppleAmberTint = FreezeBrush("#FFF7EB");
    private static readonly Brush BrushAppleRed = FreezeBrush("#C4231A");
    private static readonly Brush BrushAppleRedBorder = FreezeBrush("#FF3B30");
    private static readonly Brush BrushAppleRedTint = FreezeBrush("#FFF0EF");
    private static readonly Brush BrushNeutralText = FreezeBrush("#6E6E73");
    private static readonly Brush BrushNeutralTint = FreezeBrush("#F2F2F7");
    private static readonly Brush BrushHairlineBorder = FreezeBrush("#E5E5EA");
    private static readonly Brush BrushMutedSurface = FreezeBrush("#FAFAFC");

    private static Brush FreezeBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!;
        brush.Freeze();
        return brush;
    }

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
    public string Model => string.IsNullOrEmpty(_device.Model) ? "Memoria SD" : _device.Model;
    public DeviceType DetectedType => _device.DetectedType;
    public bool IsSafeToFormat => _device.IsSafeToFormat;
    public bool IsWriteProtected => _device.IsWriteProtected;
    public bool IsEmptySlot => _device.IsEmptyReaderSlot;
    public bool WasEjected { get; private set; }

    public void UpdateDeviceSnapshot(DeviceInfo freshDevice)
    {
        _device = freshDevice;

        if (!_device.IsSafeToFormat || _device.IsWriteProtected || _device.IsEmptyReaderSlot)
        {
            _isSelected = false;
        }

        OnPropertyChanged(nameof(Device));
        OnPropertyChanged(nameof(PortNumber));
        OnPropertyChanged(nameof(PortLabel));
        OnPropertyChanged(nameof(DriveLetter));
        OnPropertyChanged(nameof(VolumeLabel));
        OnPropertyChanged(nameof(Capacity));
        OnPropertyChanged(nameof(FileSystem));
        OnPropertyChanged(nameof(Model));
        OnPropertyChanged(nameof(DetectedType));
        OnPropertyChanged(nameof(IsSafeToFormat));
        OnPropertyChanged(nameof(IsWriteProtected));
        OnPropertyChanged(nameof(IsEmptySlot));
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(StatusDisplayMessage));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(StatusBackgroundBrush));
        OnPropertyChanged(nameof(CardBorderBrush));
        OnPropertyChanged(nameof(CardBackgroundBrush));
    }

    public void MarkCompleted(string newFileSystem, string newVolumeLabel, bool isDryRun, bool wasEjected = false)
    {
        if (!string.IsNullOrWhiteSpace(newFileSystem))
        {
            _device.CurrentFileSystem = newFileSystem;
            OnPropertyChanged(nameof(FileSystem));
        }

        if (!string.IsNullOrWhiteSpace(newVolumeLabel))
        {
            _device.VolumeLabel = newVolumeLabel;
            OnPropertyChanged(nameof(VolumeLabel));
        }

        WasEjected = wasEjected;
        ProgressPercentage = 100;
        if (wasEjected)
        {
            ProgressStepMessage = isDryRun ? "✓ Lista para retirar (Sim.)" : "✓ Lista para retirar";
        }
        else
        {
            ProgressStepMessage = isDryRun ? "✓ Formateada (Simulación)" : "✓ Formateada";
        }
        JobStatus = FormatJobStatus.Completed;
        IsSelected = false;
    }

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
                OnPropertyChanged(nameof(IsCompleted));
                OnPropertyChanged(nameof(StatusDisplayMessage));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(StatusBackgroundBrush));
                OnPropertyChanged(nameof(CardBorderBrush));
                OnPropertyChanged(nameof(CardBackgroundBrush));
            }
        }
    }

    public bool IsFormattingActive =>
        _jobStatus == FormatJobStatus.Queued ||
        _jobStatus == FormatJobStatus.Preparing ||
        _jobStatus == FormatJobStatus.Formatting ||
        _jobStatus == FormatJobStatus.Verifying;

    public bool IsCompleted => _jobStatus == FormatJobStatus.Completed;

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
            if (IsFormattingActive ||
                _jobStatus == FormatJobStatus.Completed ||
                _jobStatus == FormatJobStatus.Failed ||
                _jobStatus == FormatJobStatus.Disconnected ||
                _jobStatus == FormatJobStatus.Cancelled)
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
            if (_jobStatus == FormatJobStatus.Completed) return BrushAppleGreen;
            if (_jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected) return BrushAppleRed;
            if (_jobStatus == FormatJobStatus.Cancelled) return BrushAppleAmber;
            if (IsFormattingActive) return BrushAppleBlue;

            return _device.SafetyStatus switch
            {
                DeviceSafetyStatus.SafeRemovable => BrushNeutralText,
                DeviceSafetyStatus.WriteProtected => BrushAppleAmber,
                DeviceSafetyStatus.RequiresReview => BrushAppleAmber,
                DeviceSafetyStatus.EmptySlot => BrushNeutralText,
                _ => BrushAppleRed
            };
        }
    }

    public Brush StatusBackgroundBrush
    {
        get
        {
            if (_jobStatus == FormatJobStatus.Completed) return BrushAppleGreenTint;
            if (_jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected) return BrushAppleRedTint;
            if (_jobStatus == FormatJobStatus.Cancelled) return BrushAppleAmberTint;
            if (IsFormattingActive) return BrushAppleBlueTint;

            return _device.SafetyStatus switch
            {
                DeviceSafetyStatus.SafeRemovable => BrushNeutralTint,
                DeviceSafetyStatus.WriteProtected => BrushAppleAmberTint,
                DeviceSafetyStatus.RequiresReview => BrushAppleAmberTint,
                DeviceSafetyStatus.EmptySlot => BrushNeutralTint,
                _ => BrushAppleRedTint
            };
        }
    }

    public Brush CardBorderBrush
    {
        get
        {
            if (IsFormattingActive) return BrushAppleBlue;
            if (_jobStatus == FormatJobStatus.Completed) return _isSelected ? BrushAppleBlue : BrushAppleGreenBorder;
            if (_jobStatus == FormatJobStatus.Failed || _jobStatus == FormatJobStatus.Disconnected) return BrushAppleRedBorder;
            if (_isSelected) return BrushAppleBlue;

            return BrushHairlineBorder;
        }
    }

    public Brush CardBackgroundBrush
    {
        get
        {
            if (!_device.IsSafeToFormat) return BrushMutedSurface;
            return Brushes.White;
        }
    }
}
