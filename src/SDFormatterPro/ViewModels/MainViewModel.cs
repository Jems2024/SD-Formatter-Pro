using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SDFormatterPro.Models;
using SDFormatterPro.Services;

namespace SDFormatterPro.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly IDeviceDetectionService _deviceDetector;
    private readonly ISafetyValidationService _safetyValidator;
    private readonly IFormattingService _formattingService;
    private readonly IAppSettingsService _settingsService;
    private readonly IHistoryService _historyService;
    private readonly ILoggingService _logger;

    private readonly DispatcherTimer _autoRefreshTimer;
    private CancellationTokenSource? _formatCancellationTokenSource;

    private string _appTitle = "SD Formatter Pro";
    private string _appSubtitle = "Formatea múltiples tarjetas SD y microSD de forma segura";
    private bool _isAdmin;
    private bool _isDryRun;
    private bool _isRefreshing;
    private bool _isFormattingActive;
    private bool _selectAll = true;

    private TargetFileSystem _targetFileSystem = TargetFileSystem.exFAT;
    private bool _isQuickFormat = true;
    private string _volumeLabel = "SD_CARD";

    private double _overallProgressPercentage;
    private string _overallProgressMessage = string.Empty;

    public MainViewModel(
        IDeviceDetectionService deviceDetector,
        ISafetyValidationService safetyValidator,
        IFormattingService formattingService,
        IAppSettingsService settingsService,
        IHistoryService historyService,
        ILoggingService logger)
    {
        _deviceDetector = deviceDetector;
        _safetyValidator = safetyValidator;
        _formattingService = formattingService;
        _settingsService = settingsService;
        _historyService = historyService;
        _logger = logger;

        CheckAdminElevation();
        LoadSettings();

        Devices = new ObservableCollection<DeviceCardViewModel>();

        RefreshCommand = new RelayCommand(async () => await RefreshDevicesAsync(), () => !_isFormattingActive);
        FormatCommand = new RelayCommand(async () => await ExecuteFormatWorkflowAsync(), () => CanStartFormat());
        CancelFormatCommand = new RelayCommand(CancelFormat, () => _isFormattingActive);
        ElevateAdminCommand = new RelayCommand(ElevateAdministrator);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        OpenHistoryCommand = new RelayCommand(OpenHistory);
        OpenHelpCommand = new RelayCommand(OpenHelp);

        _deviceDetector.DevicesRefreshed += OnDevicesRefreshed;

        // Auto refresh timer
        _autoRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(2, _settingsService.CurrentSettings.AutoRefreshIntervalSeconds))
        };
        _autoRefreshTimer.Tick += async (s, e) =>
        {
            if (!_isFormattingActive && !_isRefreshing)
            {
                await RefreshDevicesAsync(isBackground: true);
            }
        };
        _autoRefreshTimer.Start();
    }

    public string AppTitle
    {
        get => _appTitle;
        set => SetProperty(ref _appTitle, value);
    }

    public string AppSubtitle
    {
        get => _appSubtitle;
        set => SetProperty(ref _appSubtitle, value);
    }

    public bool IsAdmin
    {
        get => _isAdmin;
        private set => SetProperty(ref _isAdmin, value);
    }

    public bool IsDryRun
    {
        get => _isDryRun;
        set
        {
            if (SetProperty(ref _isDryRun, value))
            {
                _settingsService.CurrentSettings.IsDryRun = value;
                _settingsService.Save();
                OnPropertyChanged(nameof(DryRunBannerVisible));
            }
        }
    }

    public bool DryRunBannerVisible => _isDryRun;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetProperty(ref _isRefreshing, value);
    }

    public bool IsFormattingActive
    {
        get => _isFormattingActive;
        private set
        {
            if (SetProperty(ref _isFormattingActive, value))
            {
                OnPropertyChanged(nameof(CanChangeOptions));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool CanChangeOptions => !_isFormattingActive;

    public ObservableCollection<DeviceCardViewModel> Devices { get; }

    public bool SelectAll
    {
        get => _selectAll;
        set
        {
            if (SetProperty(ref _selectAll, value))
            {
                foreach (var card in Devices)
                {
                    if (card.IsSafeToFormat && !card.IsWriteProtected)
                    {
                        card.IsSelected = value;
                    }
                }
                UpdateSummaryMetrics();
            }
        }
    }

    public int TotalDetectedCount => Devices.Count;

    public int SelectedCount => Devices.Count(d => d.IsSelected);

    public int ExcludedCount => Devices.Count(d => !d.IsSafeToFormat || d.IsWriteProtected);

    public string SelectedSubtitle => $"{SelectedCount} {(SelectedCount == 1 ? "tarjeta seleccionada" : "tarjetas seleccionadas")}";

    public TargetFileSystem TargetFileSystem
    {
        get => _targetFileSystem;
        set
        {
            if (SetProperty(ref _targetFileSystem, value))
            {
                OnPropertyChanged(nameof(IsAutoFsSelected));
                OnPropertyChanged(nameof(IsExFatFsSelected));
                OnPropertyChanged(nameof(IsFat32FsSelected));
            }
        }
    }

    public bool IsAutoFsSelected
    {
        get => _targetFileSystem == TargetFileSystem.Auto;
        set { if (value) TargetFileSystem = TargetFileSystem.Auto; }
    }

    public bool IsExFatFsSelected
    {
        get => _targetFileSystem == TargetFileSystem.exFAT;
        set { if (value) TargetFileSystem = TargetFileSystem.exFAT; }
    }

    public bool IsFat32FsSelected
    {
        get => _targetFileSystem == TargetFileSystem.FAT32;
        set { if (value) TargetFileSystem = TargetFileSystem.FAT32; }
    }

    public bool IsQuickFormat
    {
        get => _isQuickFormat;
        set => SetProperty(ref _isQuickFormat, value);
    }

    public string VolumeLabel
    {
        get => _volumeLabel;
        set => SetProperty(ref _volumeLabel, value);
    }

    public double OverallProgressPercentage
    {
        get => _overallProgressPercentage;
        set => SetProperty(ref _overallProgressPercentage, value);
    }

    public string OverallProgressMessage
    {
        get => _overallProgressMessage;
        set => SetProperty(ref _overallProgressMessage, value);
    }

    // Commands
    public ICommand RefreshCommand { get; }
    public ICommand FormatCommand { get; }
    public ICommand CancelFormatCommand { get; }
    public ICommand ElevateAdminCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenHistoryCommand { get; }
    public ICommand OpenHelpCommand { get; }

    // External action delegate for displaying dialogs
    public Func<ConfirmationDialogViewModel, bool?>? RequestConfirmationDialog { get; set; }
    public Action<SettingsViewModel>? RequestSettingsDialog { get; set; }
    public Action<HistoryViewModel>? RequestHistoryDialog { get; set; }

    private void CheckAdminElevation()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            IsAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            IsAdmin = false;
        }
    }

    private void LoadSettings()
    {
        var s = _settingsService.CurrentSettings;
        _isDryRun = s.IsDryRun;
        _targetFileSystem = s.DefaultFileSystem;
        _volumeLabel = s.DefaultVolumeLabel;
        _isQuickFormat = s.QuickFormatDefault;
    }

    public async Task InitializeAsync()
    {
        await RefreshDevicesAsync();
    }

    public async Task RefreshDevicesAsync(bool isBackground = false)
    {
        if (IsRefreshing) return;
        IsRefreshing = true;

        try
        {
            var rawList = await _deviceDetector.RefreshDevicesAsync();

            Application.Current?.Dispatcher?.Invoke(() =>
            {
                // Synchronize collection preserving selection where possible
                var existingSelections = Devices.Where(d => d.IsSelected).Select(d => d.Device.GetFingerprint()).ToHashSet();

                Devices.Clear();
                foreach (var device in rawList)
                {
                    // Filter: Keep main grid strictly clean with removable media
                    // Internal drives are excluded from the grid and only reflected in the safety metrics
                    if (device.SafetyStatus == DeviceSafetyStatus.ProtectedInternal ||
                        device.SafetyStatus == DeviceSafetyStatus.ProtectedSystem ||
                        device.SafetyStatus == DeviceSafetyStatus.ProtectedBoot)
                    {
                        continue;
                    }

                    var cardVm = new DeviceCardViewModel(device);

                    // Restore previous selection if still connected
                    if (existingSelections.Contains(device.GetFingerprint()))
                    {
                        cardVm.IsSelected = true;
                    }

                    cardVm.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName == nameof(DeviceCardViewModel.IsSelected))
                        {
                            UpdateSummaryMetrics();
                        }
                    };

                    Devices.Add(cardVm);
                }

                UpdateSummaryMetrics();
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to refresh devices in MainViewModel", ex);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private void OnDevicesRefreshed(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher?.Invoke(UpdateSummaryMetrics);
    }

    public void UpdateSummaryMetrics()
    {
        OnPropertyChanged(nameof(TotalDetectedCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(ExcludedCount));
        OnPropertyChanged(nameof(SelectedSubtitle));
        CommandManager.InvalidateRequerySuggested();
    }

    private bool CanStartFormat()
    {
        return !IsFormattingActive && SelectedCount > 0 && Devices.Any(d => d.IsSelected && d.IsSafeToFormat);
    }

    private async Task ExecuteFormatWorkflowAsync()
    {
        var selectedCards = Devices.Where(d => d.IsSelected && d.IsSafeToFormat).ToList();
        if (selectedCards.Count == 0) return;

        // 1. CONFIRMATION DIALOG
        var confirmVm = new ConfirmationDialogViewModel(selectedCards);
        bool? confirmed = RequestConfirmationDialog?.Invoke(confirmVm);

        if (confirmed != true)
        {
            _logger.Info("Format operation cancelled by operator at confirmation dialog.");
            return;
        }

        // 2. PREPARE PARALLEL BATCH
        _formatCancellationTokenSource = new CancellationTokenSource();
        var token = _formatCancellationTokenSource.Token;

        IsFormattingActive = true;
        OverallProgressPercentage = 0;
        OverallProgressMessage = $"Preparando {selectedCards.Count} memorias...";

        int totalToFormat = selectedCards.Count;
        int completedCount = 0;
        int maxConcurrency = Math.Max(1, _settingsService.CurrentSettings.MaxParallelFormats);
        var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);

        var formatOptions = new FormatOptions
        {
            FileSystem = _targetFileSystem,
            VolumeLabel = _volumeLabel,
            QuickFormat = _isQuickFormat,
            VerifyAfterFormat = _settingsService.CurrentSettings.VerifyAfterFormat,
            EjectAfterFormat = _settingsService.CurrentSettings.EjectAfterFormat,
            IsDryRun = _isDryRun
        };

        // Mark all selected cards as Queued
        foreach (var card in selectedCards)
        {
            card.JobStatus = FormatJobStatus.Queued;
            card.ProgressPercentage = 0;
            card.ProgressStepMessage = "En cola";
        }

        var tasks = selectedCards.Select(async card =>
        {
            await semaphore.WaitAsync(token);
            try
            {
                if (token.IsCancellationRequested)
                {
                    card.JobStatus = FormatJobStatus.Cancelled;
                    card.ProgressStepMessage = "Cancelado";
                    return;
                }

                var progressHandler = new Progress<FormatProgressInfo>(p =>
                {
                    card.JobStatus = p.Status;
                    card.ProgressPercentage = p.Percentage;
                    card.ProgressStepMessage = p.StepMessage;
                });

                await _formattingService.FormatDeviceAsync(card.Device, formatOptions, progressHandler, token);
            }
            catch (Exception ex)
            {
                card.JobStatus = FormatJobStatus.Failed;
                card.ProgressStepMessage = $"Error: {ex.Message}";
                _logger.Error($"Exception during format of {card.DriveLetter}", ex);
            }
            finally
            {
                semaphore.Release();
                int currentCompleted = Interlocked.Increment(ref completedCount);
                double pct = (double)currentCompleted / totalToFormat * 100.0;

                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    OverallProgressPercentage = pct;
                    OverallProgressMessage = $"{currentCompleted} / {totalToFormat} completadas";
                });
            }
        });

        try
        {
            await Task.WhenAll(tasks);
            OverallProgressMessage = $"Operación completada ({completedCount} de {totalToFormat})";
        }
        catch (OperationCanceledException)
        {
            OverallProgressMessage = "Operación cancelada por el usuario";
        }
        finally
        {
            IsFormattingActive = false;
            semaphore.Dispose();
            _formatCancellationTokenSource?.Dispose();
            _formatCancellationTokenSource = null;

            // Trigger a device refresh after formatting to get fresh filesystem data
            await Task.Delay(1500);
            await RefreshDevicesAsync();
        }
    }

    private void CancelFormat()
    {
        _formatCancellationTokenSource?.Cancel();
    }

    private void ElevateAdministrator()
    {
        try
        {
            var processInfo = new ProcessStartInfo
            {
                FileName = Process.GetCurrentProcess().MainModule?.FileName ?? "SDFormatterPro.exe",
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(processInfo);
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            _logger.Warn($"Operator declined or elevation failed: {ex.Message}");
        }
    }

    private void OpenSettings()
    {
        var vm = new SettingsViewModel(_settingsService, _logger);
        RequestSettingsDialog?.Invoke(vm);
        // Sync dry run flag
        IsDryRun = _settingsService.CurrentSettings.IsDryRun;
    }

    private void OpenHistory()
    {
        var vm = new HistoryViewModel(_historyService);
        RequestHistoryDialog?.Invoke(vm);
    }

    private void OpenHelp()
    {
        MessageBox.Show(
            "SD Formatter Pro\n\n" +
            "Herramienta profesional para el formateo seguro y simultáneo de múltiples tarjetas SD y microSD.\n\n" +
            "Seguridad de datos:\n" +
            "• El sistema bloquea de forma estricta unidades del sistema, discos de arranque y discos fijos internos.\n" +
            "• Los discos USB externos (SSD/HDD) requieren revisión y no se seleccionan automáticamente.\n" +
            "• Revalidación física antes de cada formateo.\n\n" +
            "Para dudas o soporte, consulte el registro en la configuración.",
            "Acerca de SD Formatter Pro",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
