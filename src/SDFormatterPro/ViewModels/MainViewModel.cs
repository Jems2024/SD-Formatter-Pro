using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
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
    private string _appSubtitle = "Formateo múltiple y seguro para memorias SD y microSD";
    private bool _isAdmin;
    private bool _isDryRun;
    private bool _isRefreshing;
    private bool _isFormattingActive;
    private bool _selectAll = true;
    private bool _updatingSelectAllInternally;

    private TargetFileSystem _targetFileSystem = TargetFileSystem.exFAT;
    private bool _isQuickFormat = true;
    private string _volumeLabel = "SD_CARD";

    private double _overallProgressPercentage;
    private string _overallProgressMessage = string.Empty;

    private bool _hasCompletionBanner;
    private bool _lastBatchAllSucceeded = true;
    private string _completionBannerText = string.Empty;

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
        DismissBannerCommand = new RelayCommand(() => HasCompletionBanner = false);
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
                if (_updatingSelectAllInternally) return;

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

    public int CompletedCount => Devices.Count(d => d.IsCompleted);

    public int ExcludedCount => _deviceDetector.GetDetectedDevices()
        .Count(d => !d.IsSafeToFormat || d.IsWriteProtected);

    public string SelectedSubtitle => $"{SelectedCount} {(SelectedCount == 1 ? "seleccionada" : "seleccionadas")}";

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

    public bool HasCompletionBanner
    {
        get => _hasCompletionBanner;
        set => SetProperty(ref _hasCompletionBanner, value);
    }

    public bool LastBatchAllSucceeded
    {
        get => _lastBatchAllSucceeded;
        set => SetProperty(ref _lastBatchAllSucceeded, value);
    }

    public string CompletionBannerText
    {
        get => _completionBannerText;
        set => SetProperty(ref _completionBannerText, value);
    }

    // Commands
    public ICommand RefreshCommand { get; }
    public ICommand FormatCommand { get; }
    public ICommand CancelFormatCommand { get; }
    public ICommand DismissBannerCommand { get; }
    public ICommand ElevateAdminCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenHistoryCommand { get; }
    public ICommand OpenHelpCommand { get; }

    // External action delegates for displaying dialogs
    public Func<ConfirmationDialogViewModel, bool?>? RequestConfirmationDialog { get; set; }
    public Action<CompletionDialogViewModel>? RequestCompletionDialog { get; set; }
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
        if (IsRefreshing || IsFormattingActive) return;
        IsRefreshing = true;

        try
        {
            var rawList = await _deviceDetector.RefreshDevicesAsync();

            void ReconcileOnUi()
            {
                var visibleDevices = rawList
                    .Where(device =>
                        device.SafetyStatus != DeviceSafetyStatus.ProtectedInternal &&
                        device.SafetyStatus != DeviceSafetyStatus.ProtectedSystem &&
                        device.SafetyStatus != DeviceSafetyStatus.ProtectedBoot)
                    .ToList();

                var incomingKeys = visibleDevices
                    .Select(d => d.GetHardwareKey())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // 1. Remove cards that were physically unplugged or swapped out
                for (int i = Devices.Count - 1; i >= 0; i--)
                {
                    if (!incomingKeys.Contains(Devices[i].Device.GetHardwareKey()))
                    {
                        Devices.RemoveAt(i);
                    }
                }

                // 2. Update existing cards in-place (preserving Completed / Failed status!) or insert newly connected cards
                foreach (var device in visibleDevices)
                {
                    string hwKey = device.GetHardwareKey();
                    var existingCard = Devices.FirstOrDefault(c =>
                        string.Equals(c.Device.GetHardwareKey(), hwKey, StringComparison.OrdinalIgnoreCase));

                    if (existingCard != null)
                    {
                        existingCard.UpdateDeviceSnapshot(device);
                    }
                    else
                    {
                        var cardVm = new DeviceCardViewModel(device);
                        cardVm.PropertyChanged += (s, e) =>
                        {
                            if (e.PropertyName == nameof(DeviceCardViewModel.IsSelected) ||
                                e.PropertyName == nameof(DeviceCardViewModel.JobStatus))
                            {
                                UpdateSummaryMetrics();
                            }
                        };
                        Devices.Add(cardVm);
                    }
                }

                if (Devices.Count == 0)
                {
                    HasCompletionBanner = false;
                }

                UpdateSummaryMetrics();
            }

            if (Application.Current?.Dispatcher != null)
            {
                Application.Current.Dispatcher.Invoke(ReconcileOnUi);
            }
            else
            {
                ReconcileOnUi();
            }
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
        if (Application.Current?.Dispatcher != null)
        {
            Application.Current.Dispatcher.Invoke(UpdateSummaryMetrics);
        }
        else
        {
            UpdateSummaryMetrics();
        }
    }

    public void UpdateSummaryMetrics()
    {
        var eligible = Devices.Where(d => d.IsSafeToFormat && !d.IsWriteProtected).ToList();
        bool allChecked = eligible.Count > 0 && eligible.All(d => d.IsSelected);
        if (_selectAll != allChecked)
        {
            _updatingSelectAllInternally = true;
            SetProperty(ref _selectAll, allChecked, nameof(SelectAll));
            _updatingSelectAllInternally = false;
        }

        OnPropertyChanged(nameof(TotalDetectedCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CompletedCount));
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

        HasCompletionBanner = false;
        IsFormattingActive = true;
        OverallProgressPercentage = 0;
        OverallProgressMessage = $"Preparando {selectedCards.Count} {(selectedCards.Count == 1 ? "memoria" : "memorias")}...";

        int totalToFormat = selectedCards.Count;
        int completedCount = 0;
        int succeededCount = 0;
        int maxConcurrency = Math.Max(1, _settingsService.CurrentSettings.MaxParallelFormats);
        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);

        bool isDryRunSnapshot = _isDryRun;
        var formatOptions = new FormatOptions
        {
            FileSystem = _targetFileSystem,
            VolumeLabel = _volumeLabel,
            QuickFormat = _isQuickFormat,
            VerifyAfterFormat = _settingsService.CurrentSettings.VerifyAfterFormat,
            EjectAfterFormat = _settingsService.CurrentSettings.EjectAfterFormat,
            IsDryRun = isDryRunSnapshot
        };

        // Mark all selected cards as Queued
        foreach (var card in selectedCards)
        {
            card.JobStatus = FormatJobStatus.Queued;
            card.ProgressPercentage = 0;
            card.ProgressStepMessage = "En cola...";
        }

        var completionItems = new ConcurrentBag<(int Order, CompletionCardItem Item)>();

        var tasks = selectedCards.Select(async (card, index) =>
        {
            bool acquired = false;
            try
            {
                await semaphore.WaitAsync(token);
                acquired = true;

                if (token.IsCancellationRequested)
                {
                    InvokeUi(() =>
                    {
                        card.JobStatus = FormatJobStatus.Cancelled;
                        card.ProgressStepMessage = "Cancelado";
                    });
                    return;
                }

                var progressHandler = new Progress<FormatProgressInfo>(p =>
                {
                    // Do not overwrite final Completed/Failed state if late async progress callback arrives
                    if (card.JobStatus == FormatJobStatus.Completed && p.Status != FormatJobStatus.Completed)
                    {
                        return;
                    }
                    card.JobStatus = p.Status;
                    card.ProgressPercentage = p.Percentage;
                    card.ProgressStepMessage = p.StepMessage;
                });

                var result = await _formattingService.FormatDeviceAsync(card.Device, formatOptions, progressHandler, token);

                if (result.Success)
                {
                    Interlocked.Increment(ref succeededCount);
                    InvokeUi(() =>
                    {
                        card.MarkCompleted(result.NewFileSystem, result.NewVolumeLabel, isDryRunSnapshot);
                    });

                    completionItems.Add((index, new CompletionCardItem
                    {
                        DriveLetter = card.DriveLetter,
                        PortLabel = card.PortLabel,
                        Capacity = card.Capacity,
                        FileSystem = result.NewFileSystem,
                        Success = true,
                        StatusText = "✓ Formateada"
                    }));
                }
                else
                {
                    string errMsg = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Error al formatear" : result.ErrorMessage;
                    bool disconnected = errMsg.Contains("desconectado", StringComparison.OrdinalIgnoreCase);

                    InvokeUi(() =>
                    {
                        card.ProgressPercentage = 0;
                        card.ProgressStepMessage = disconnected ? "Dispositivo desconectado" : "Error al formatear";
                        card.JobStatus = disconnected ? FormatJobStatus.Disconnected : FormatJobStatus.Failed;
                    });

                    completionItems.Add((index, new CompletionCardItem
                    {
                        DriveLetter = card.DriveLetter,
                        PortLabel = card.PortLabel,
                        Capacity = card.Capacity,
                        FileSystem = card.FileSystem,
                        Success = false,
                        StatusText = disconnected ? "Desconectada" : "Error"
                    }));
                }
            }
            catch (OperationCanceledException)
            {
                InvokeUi(() =>
                {
                    card.ProgressPercentage = 0;
                    card.ProgressStepMessage = "Cancelado";
                    card.JobStatus = FormatJobStatus.Cancelled;
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"Exception during format of {card.DriveLetter}", ex);
                InvokeUi(() =>
                {
                    card.ProgressPercentage = 0;
                    card.ProgressStepMessage = "Error al formatear";
                    card.JobStatus = FormatJobStatus.Failed;
                });

                completionItems.Add((index, new CompletionCardItem
                {
                    DriveLetter = card.DriveLetter,
                    PortLabel = card.PortLabel,
                    Capacity = card.Capacity,
                    FileSystem = card.FileSystem,
                    Success = false,
                    StatusText = "Error"
                }));
            }
            finally
            {
                if (acquired)
                {
                    semaphore.Release();
                }

                int currentCompleted = Interlocked.Increment(ref completedCount);
                double pct = (double)currentCompleted / totalToFormat * 100.0;

                InvokeUi(() =>
                {
                    OverallProgressPercentage = pct;
                    OverallProgressMessage = $"{currentCompleted} de {totalToFormat} completadas";
                });
            }
        });

        bool wasCancelled = false;
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            OverallProgressMessage = "Operación cancelada por el usuario";
        }
        finally
        {
            wasCancelled = wasCancelled || token.IsCancellationRequested;
            IsFormattingActive = false;
            _formatCancellationTokenSource?.Dispose();
            _formatCancellationTokenSource = null;
            UpdateSummaryMetrics();
        }

        // Refresh underlying disk snapshots WITHOUT resetting Completed/Failed states
        await Task.Delay(700);
        await RefreshDevicesAsync(isBackground: true);

        if (!wasCancelled && completionItems.Count > 0)
        {
            var orderedResults = completionItems
                .OrderBy(x => x.Order)
                .Select(x => x.Item)
                .ToList();

            LastBatchAllSucceeded = succeededCount == totalToFormat;
            CompletionBannerText = LastBatchAllSucceeded
                ? (totalToFormat == 1
                    ? "✓ 1 memoria formateada correctamente"
                    : $"✓ {succeededCount} memorias formateadas correctamente")
                : $"{succeededCount} de {totalToFormat} memorias formateadas correctamente";
            HasCompletionBanner = true;

            // Present clean confirmation dialog to the user
            var completionVm = new CompletionDialogViewModel(orderedResults, isDryRunSnapshot);
            RequestCompletionDialog?.Invoke(completionVm);
        }
    }

    private static void InvokeUi(Action action)
    {
        if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.Invoke(action);
        }
        else
        {
            action();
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
            "Herramienta minimalista y segura para el formateo simultáneo de múltiples tarjetas SD y microSD.\n\n" +
            "Protección integrada:\n" +
            "• Bloqueo estricto de unidades del sistema, discos de arranque y discos fijos internos.\n" +
            "• Discos USB externos (SSD/HDD) excluidos de la selección automática.\n" +
            "• Revalidación física antes de formatear cada memoria.",
            "Acerca de SD Formatter Pro",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
