using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Media;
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

    private readonly DispatcherTimer _fallbackRefreshTimer;
    private readonly DispatcherTimer _hardwareEventDebounceTimer;
    private CancellationTokenSource? _formatCancellationTokenSource;

    private string _appTitle = "SD Formatter Pro";
    private string _appSubtitle = "Formateo múltiple y seguro para memorias SD y microSD";
    private bool _isAdmin;
    private bool _isDryRun;
    private bool _isRefreshing;
    private bool _pendingRefreshAfterCurrent;
    private bool _isFormattingActive;
    private bool _selectAll = true;
    private bool _updatingSelectAllInternally;

    private TargetFileSystem _targetFileSystem = TargetFileSystem.exFAT;
    private bool _isQuickFormat = true;
    private string _volumeLabel = "SD_CARD";
    private bool _autoNumberLabels;
    private bool _ejectAfterFormat;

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
        SwitchToAutoFsCommand = new RelayCommand(() => TargetFileSystem = TargetFileSystem.Auto);
        ElevateAdminCommand = new RelayCommand(ElevateAdministrator);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        OpenHistoryCommand = new RelayCommand(OpenHistory);
        OpenHelpCommand = new RelayCommand(OpenHelp);

        _deviceDetector.DevicesRefreshed += OnDevicesRefreshed;

        // Coalesces bursts of WM_DEVICECHANGE messages (e.g. plugging in a 10-slot USB hub) into ONE scan
        _hardwareEventDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(420)
        };
        _hardwareEventDebounceTimer.Tick += async (s, e) =>
        {
            _hardwareEventDebounceTimer.Stop();
            await RefreshDevicesAsync(isBackground: false);
        };

        // Low-frequency fallback timer (30s) so idle CPU stays near 0% while WM_DEVICECHANGE handles hot-swap instantly
        int fallbackSec = Math.Max(15, _settingsService.CurrentSettings.AutoRefreshIntervalSeconds);
        _fallbackRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(fallbackSec)
        };
        _fallbackRefreshTimer.Tick += async (s, e) =>
        {
            if (!_isFormattingActive && !_isRefreshing)
            {
                await RefreshDevicesAsync(isBackground: true);
            }
        };
        _fallbackRefreshTimer.Start();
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

    public string FormatButtonText => SelectedCount switch
    {
        <= 0 => "Formatear ahora",
        1 => "Formatear 1 memoria",
        _ => $"Formatear {SelectedCount} memorias"
    };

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
                OnPropertyChanged(nameof(Fat32LargeCardWarningVisible));
                OnPropertyChanged(nameof(LabelPreviewHint));
                OnPropertyChanged(nameof(ShowLabelPreviewHint));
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

    public bool Fat32LargeCardWarningVisible =>
        _targetFileSystem == TargetFileSystem.FAT32 &&
        Devices.Any(d => d.IsSelected && d.Device.CapacityBytes > FormatOptions.Fat32MaxWindowsBytes);

    public bool IsQuickFormat
    {
        get => _isQuickFormat;
        set => SetProperty(ref _isQuickFormat, value);
    }

    public string VolumeLabel
    {
        get => _volumeLabel;
        set
        {
            if (SetProperty(ref _volumeLabel, value))
            {
                OnPropertyChanged(nameof(LabelPreviewHint));
                OnPropertyChanged(nameof(ShowLabelPreviewHint));
            }
        }
    }

    public bool AutoNumberLabels
    {
        get => _autoNumberLabels;
        set
        {
            if (SetProperty(ref _autoNumberLabels, value))
            {
                _settingsService.CurrentSettings.AutoNumberLabels = value;
                _settingsService.Save();
                OnPropertyChanged(nameof(LabelPreviewHint));
                OnPropertyChanged(nameof(ShowLabelPreviewHint));
            }
        }
    }

    public bool EjectAfterFormat
    {
        get => _ejectAfterFormat;
        set
        {
            if (SetProperty(ref _ejectAfterFormat, value))
            {
                _settingsService.CurrentSettings.EjectAfterFormat = value;
                _settingsService.Save();
            }
        }
    }

    public bool ShowLabelPreviewHint
    {
        get
        {
            if (_autoNumberLabels) return true;
            string sampleFs = _targetFileSystem == TargetFileSystem.FAT32 ? "FAT32" : "exFAT";
            string sanitized = FormatOptions.SanitizeVolumeLabel(_volumeLabel, sampleFs);
            return !string.Equals((_volumeLabel ?? string.Empty).Trim(), sanitized, StringComparison.Ordinal);
        }
    }

    public string LabelPreviewHint
    {
        get
        {
            string sampleFs = _targetFileSystem == TargetFileSystem.FAT32 ? "FAT32" : "exFAT";
            if (_autoNumberLabels)
            {
                string p1 = FormatOptions.SanitizeVolumeLabel(_volumeLabel, sampleFs, 1);
                string p2 = FormatOptions.SanitizeVolumeLabel(_volumeLabel, sampleFs, 2);
                return $"{p1}, {p2}…";
            }
            return FormatOptions.SanitizeVolumeLabel(_volumeLabel, sampleFs);
        }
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
    public ICommand SwitchToAutoFsCommand { get; }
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
        _autoNumberLabels = s.AutoNumberLabels;
        _isQuickFormat = s.QuickFormatDefault;
        _ejectAfterFormat = s.EjectAfterFormat;
    }

    public async Task InitializeAsync()
    {
        await RefreshDevicesAsync();
    }

    /// <summary>
    /// Debounces rapid Windows WM_DEVICECHANGE notifications into a single clean hardware scan.
    /// </summary>
    public void RequestHardwareRefreshDebounced()
    {
        if (_isFormattingActive) return;
        _hardwareEventDebounceTimer.Stop();
        _hardwareEventDebounceTimer.Start();
    }

    public async Task RefreshDevicesAsync(bool isBackground = false)
    {
        if (IsFormattingActive) return;

        if (IsRefreshing)
        {
            // Queue one follow-up refresh so hot-swap events arriving mid-scan are never lost
            _pendingRefreshAfterCurrent = true;
            return;
        }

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
                    .OrderBy(device => DeviceInfo.NormalizeDriveLetter(device.DriveLetter), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(device => device.PhysicalDiskNumber)
                    .ThenBy(device => device.PortNumber)
                    .ToList();

                for (int idx = 0; idx < visibleDevices.Count; idx++)
                {
                    visibleDevices[idx].PortNumber = idx + 1;
                }

                var incomingKeys = visibleDevices
                    .Select(d => d.GetHardwareKey())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var emptySlotDrives = visibleDevices
                    .Where(d => d.IsEmptyReaderSlot)
                    .Select(d => DeviceInfo.NormalizeDriveLetter(d.DriveLetter))
                    .Where(l => !string.IsNullOrEmpty(l))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // 1. Remove cards that were physically unplugged or swapped out
                for (int i = Devices.Count - 1; i >= 0; i--)
                {
                    var card = Devices[i];
                    if (incomingKeys.Contains(card.Device.GetHardwareKey()))
                    {
                        continue;
                    }

                    // Keep safely-ejected card visible as "✓ Lista para retirar" if reader slot is still present
                    if (card.IsCompleted && card.WasEjected &&
                        emptySlotDrives.Contains(DeviceInfo.NormalizeDriveLetter(card.DriveLetter)))
                    {
                        continue;
                    }

                    Devices.RemoveAt(i);
                }

                // 2. Update existing cards in-place (preserving Completed / Failed status!) or insert newly connected cards
                foreach (var device in visibleDevices)
                {
                    string cleanLetter = DeviceInfo.NormalizeDriveLetter(device.DriveLetter);
                    if (device.IsEmptyReaderSlot &&
                        Devices.Any(c => c.IsCompleted && c.WasEjected &&
                                         string.Equals(DeviceInfo.NormalizeDriveLetter(c.DriveLetter), cleanLetter, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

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

                // 3. Ensure grid order always matches sorted DriveLetter / PortNumber order
                var orderedCards = Devices
                    .OrderBy(c => DeviceInfo.NormalizeDriveLetter(c.DriveLetter), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.Device.PhysicalDiskNumber)
                    .ThenBy(c => c.PortNumber)
                    .ToList();

                for (int targetIndex = 0; targetIndex < orderedCards.Count; targetIndex++)
                {
                    int currentIndex = Devices.IndexOf(orderedCards[targetIndex]);
                    if (currentIndex != targetIndex && currentIndex >= 0)
                    {
                        Devices.Move(currentIndex, targetIndex);
                    }
                }

                if (Devices.Count == 0)
                {
                    HasCompletionBanner = false;
                }

                UpdateSummaryMetrics();
            }

            InvokeUi(ReconcileOnUi);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to refresh devices in MainViewModel", ex);
        }
        finally
        {
            IsRefreshing = false;
        }

        if (_pendingRefreshAfterCurrent && !IsFormattingActive)
        {
            _pendingRefreshAfterCurrent = false;
            await RefreshDevicesAsync(isBackground: false);
        }
    }

    private void OnDevicesRefreshed(object? sender, EventArgs e)
    {
        InvokeUi(UpdateSummaryMetrics);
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
        OnPropertyChanged(nameof(FormatButtonText));
        OnPropertyChanged(nameof(Fat32LargeCardWarningVisible));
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
            AutoNumberLabels = _autoNumberLabels,
            QuickFormat = _isQuickFormat,
            VerifyAfterFormat = _settingsService.CurrentSettings.VerifyAfterFormat,
            EjectAfterFormat = _ejectAfterFormat,
            IsDryRun = isDryRunSnapshot
        };

        foreach (var card in selectedCards)
        {
            card.JobStatus = FormatJobStatus.Queued;
            card.ProgressPercentage = 0;
            card.ProgressStepMessage = "En cola...";
        }

        var completionItems = new ConcurrentBag<(int Order, CompletionCardItem Item)>();

        var tasks = selectedCards.Select(async (card, index) =>
        {
            int seqNumber = index + 1;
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
                    if (card.JobStatus == FormatJobStatus.Completed && p.Status != FormatJobStatus.Completed)
                    {
                        return;
                    }
                    card.JobStatus = p.Status;
                    card.ProgressPercentage = p.Percentage;
                    card.ProgressStepMessage = p.StepMessage;
                });

                var result = await _formattingService.FormatDeviceAsync(
                    card.Device,
                    formatOptions,
                    progressHandler,
                    token,
                    seqNumber);

                if (result.Success)
                {
                    Interlocked.Increment(ref succeededCount);
                    InvokeUi(() =>
                    {
                        card.MarkCompleted(result.NewFileSystem, result.NewVolumeLabel, isDryRunSnapshot, result.WasEjected);
                    });

                    completionItems.Add((index, new CompletionCardItem
                    {
                        DriveLetter = card.DriveLetter,
                        PortLabel = card.PortLabel,
                        Capacity = card.Capacity,
                        FileSystem = string.IsNullOrEmpty(result.NewVolumeLabel)
                            ? result.NewFileSystem
                            : $"{result.NewFileSystem} · {result.NewVolumeLabel}",
                        Success = true,
                        StatusText = result.WasEjected ? "✓ Lista para retirar" : "✓ Formateada"
                    }));
                }
                else
                {
                    string errMsg = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Error al formatear" : result.ErrorMessage;
                    bool disconnected = errMsg.Contains("desconectado", StringComparison.OrdinalIgnoreCase);

                    InvokeUi(() =>
                    {
                        card.ProgressPercentage = 0;
                        card.ProgressStepMessage = disconnected ? "Dispositivo desconectado" : errMsg;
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

        await Task.Delay(500);
        await RefreshDevicesAsync(isBackground: true);

        if (!wasCancelled && completionItems.Count > 0)
        {
            var orderedResults = completionItems
                .OrderBy(x => x.Order)
                .Select(x => x.Item)
                .ToList();

            LastBatchAllSucceeded = succeededCount == totalToFormat;
            string ejectSuffix = _ejectAfterFormat && LastBatchAllSucceeded ? " · Listas para retirar" : string.Empty;
            CompletionBannerText = LastBatchAllSucceeded
                ? (totalToFormat == 1
                    ? $"✓ 1 memoria formateada correctamente{ejectSuffix}"
                    : $"✓ {succeededCount} memorias formateadas correctamente{ejectSuffix}")
                : $"{succeededCount} de {totalToFormat} memorias formateadas correctamente";
            HasCompletionBanner = true;

            if (RequestCompletionDialog != null)
            {
                try { SystemSounds.Asterisk.Play(); } catch { /* ignore audio failure */ }
                var completionVm = new CompletionDialogViewModel(orderedResults, isDryRunSnapshot);
                RequestCompletionDialog.Invoke(completionVm);
            }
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
        LoadSettings();
        OnPropertyChanged(nameof(IsDryRun));
        OnPropertyChanged(nameof(DryRunBannerVisible));
        OnPropertyChanged(nameof(AutoNumberLabels));
        OnPropertyChanged(nameof(EjectAfterFormat));
        OnPropertyChanged(nameof(LabelPreviewHint));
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
            "Tecnología y seguridad:\n" +
            "• Formateador nativo de Windows (format.com) con aislamiento por proceso.\n" +
            "• Bloqueo estricto de discos internos, arranque y unidades del sistema.\n" +
            "• Vaciado de caché NAND y extracción segura opcional al finalizar.",
            "Acerca de SD Formatter Pro",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
