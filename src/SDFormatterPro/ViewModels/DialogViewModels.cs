using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using SDFormatterPro.Models;
using SDFormatterPro.Services;

namespace SDFormatterPro.ViewModels;

public class ConfirmationDialogViewModel : ViewModelBase
{
    public string Title { get; }
    public string WarningMessage { get; }
    public IReadOnlyList<DeviceCardViewModel> SelectedCards { get; }
    public string ConfirmButtonText { get; }

    public ConfirmationDialogViewModel(IReadOnlyList<DeviceCardViewModel> selectedCards)
    {
        SelectedCards = selectedCards;
        int count = selectedCards.Count;
        Title = $"Vas a formatear {count} {(count == 1 ? "memoria" : "memorias")}.";
        WarningMessage = "Todos los datos de estas memorias se eliminarán de forma permanente. Asegúrate de haber guardado cualquier archivo importante antes de continuar.";
        ConfirmButtonText = $"Formatear {count} {(count == 1 ? "memoria" : "memorias")}";
    }
}

public class CompletionCardItem
{
    public string DriveLetter { get; init; } = string.Empty;
    public string PortLabel { get; init; } = string.Empty;
    public string Capacity { get; init; } = string.Empty;
    public string FileSystem { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string StatusText { get; init; } = string.Empty;
}

public class CompletionDialogViewModel : ViewModelBase
{
    public bool AllSucceeded { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public IReadOnlyList<CompletionCardItem> Items { get; }

    public CompletionDialogViewModel(IReadOnlyList<CompletionCardItem> items, bool isDryRun)
    {
        Items = items;
        int total = items.Count;
        int ok = 0;
        foreach (var item in items)
        {
            if (item.Success) ok++;
        }

        AllSucceeded = ok == total && total > 0;
        string dryRunTag = isDryRun ? " (Modo simulación)" : string.Empty;

        if (AllSucceeded)
        {
            Title = $"Formateo completado{dryRunTag}";
            Subtitle = total == 1
                ? "La memoria se ha formateado y verificado correctamente."
                : $"Las {total} memorias se han formateado y verificado correctamente.";
        }
        else
        {
            Title = $"Proceso finalizado{dryRunTag}";
            Subtitle = $"{ok} de {total} memorias se formatearon correctamente. Revisa el estado individual de las unidades.";
        }
    }
}

public class SettingsViewModel : ViewModelBase
{
    private readonly IAppSettingsService _settingsService;
    private readonly ILoggingService _logger;
    private int _maxParallelFormats;
    private TargetFileSystem _defaultFileSystem;
    private string _defaultVolumeLabel;
    private bool _autoNumberLabels;
    private bool _quickFormatDefault;
    private bool _verifyAfterFormat;
    private bool _ejectAfterFormat;
    private bool _isDryRun;
    private int _autoRefreshIntervalSeconds;

    public SettingsViewModel(IAppSettingsService settingsService, ILoggingService logger)
    {
        _settingsService = settingsService;
        _logger = logger;
        var s = _settingsService.CurrentSettings;

        _maxParallelFormats = s.MaxParallelFormats;
        _defaultFileSystem = s.DefaultFileSystem;
        _defaultVolumeLabel = s.DefaultVolumeLabel;
        _autoNumberLabels = s.AutoNumberLabels;
        _quickFormatDefault = s.QuickFormatDefault;
        _verifyAfterFormat = s.VerifyAfterFormat;
        _ejectAfterFormat = s.EjectAfterFormat;
        _isDryRun = s.IsDryRun;
        _autoRefreshIntervalSeconds = s.AutoRefreshIntervalSeconds;

        OpenLogsFolderCommand = new RelayCommand(OpenLogsFolder);
    }

    public int MaxParallelFormats
    {
        get => _maxParallelFormats;
        set => SetProperty(ref _maxParallelFormats, Math.Clamp(value, 1, 16));
    }

    public TargetFileSystem DefaultFileSystem
    {
        get => _defaultFileSystem;
        set => SetProperty(ref _defaultFileSystem, value);
    }

    public string DefaultVolumeLabel
    {
        get => _defaultVolumeLabel;
        set => SetProperty(ref _defaultVolumeLabel, value);
    }

    public bool AutoNumberLabels
    {
        get => _autoNumberLabels;
        set => SetProperty(ref _autoNumberLabels, value);
    }

    public bool QuickFormatDefault
    {
        get => _quickFormatDefault;
        set => SetProperty(ref _quickFormatDefault, value);
    }

    public bool VerifyAfterFormat
    {
        get => _verifyAfterFormat;
        set => SetProperty(ref _verifyAfterFormat, value);
    }

    public bool EjectAfterFormat
    {
        get => _ejectAfterFormat;
        set => SetProperty(ref _ejectAfterFormat, value);
    }

    public bool IsDryRun
    {
        get => _isDryRun;
        set => SetProperty(ref _isDryRun, value);
    }

    public int AutoRefreshIntervalSeconds
    {
        get => _autoRefreshIntervalSeconds;
        set => SetProperty(ref _autoRefreshIntervalSeconds, Math.Clamp(value, 1, 60));
    }

    public string LogFilePath => _logger.GetLogFilePath();

    public ICommand OpenLogsFolderCommand { get; }

    private void OpenLogsFolder()
    {
        try
        {
            string dir = Path.GetDirectoryName(LogFilePath) ?? string.Empty;
            if (Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
            }
        }
        catch
        {
            // ignore
        }
    }

    public void SaveSettings()
    {
        var s = _settingsService.CurrentSettings;
        s.MaxParallelFormats = _maxParallelFormats;
        s.DefaultFileSystem = _defaultFileSystem;
        s.DefaultVolumeLabel = _defaultVolumeLabel;
        s.AutoNumberLabels = _autoNumberLabels;
        s.QuickFormatDefault = _quickFormatDefault;
        s.VerifyAfterFormat = _verifyAfterFormat;
        s.EjectAfterFormat = _ejectAfterFormat;
        s.IsDryRun = _isDryRun;
        s.AutoRefreshIntervalSeconds = _autoRefreshIntervalSeconds;
        _settingsService.Save();
    }
}

public class HistoryViewModel : ViewModelBase
{
    private readonly IHistoryService _historyService;
    private IReadOnlyList<HistoryEntry> _entries;

    public HistoryViewModel(IHistoryService historyService)
    {
        _historyService = historyService;
        _entries = _historyService.GetHistory();
        ClearHistoryCommand = new RelayCommand(ClearHistory);
    }

    public IReadOnlyList<HistoryEntry> Entries
    {
        get => _entries;
        private set => SetProperty(ref _entries, value);
    }

    public ICommand ClearHistoryCommand { get; }

    private void ClearHistory()
    {
        _historyService.Clear();
        Entries = _historyService.GetHistory();
    }
}
