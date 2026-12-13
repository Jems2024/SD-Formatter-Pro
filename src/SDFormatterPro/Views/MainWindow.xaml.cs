using System;
using System.Windows;
using System.Windows.Interop;
using SDFormatterPro.ViewModels;

namespace SDFormatterPro.Views;

public partial class MainWindow : Window
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

    private readonly MainViewModel _viewModel;
    private HwndSource? _hwndSource;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        ApplyComfortableWindowBounds();

        _viewModel = viewModel;
        DataContext = _viewModel;

        // Hook dialog requests
        _viewModel.RequestConfirmationDialog = vm =>
        {
            var dialog = new ConfirmationDialog(vm) { Owner = this };
            return dialog.ShowDialog();
        };

        _viewModel.RequestCompletionDialog = vm =>
        {
            var dialog = new CompletionDialog(vm) { Owner = this };
            dialog.ShowDialog();
        };

        _viewModel.RequestSettingsDialog = vm =>
        {
            var dialog = new SettingsDialog(vm) { Owner = this };
            dialog.ShowDialog();
        };

        _viewModel.RequestHistoryDialog = vm =>
        {
            var dialog = new HistoryDialog(vm) { Owner = this };
            dialog.ShowDialog();
        };

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private void ApplyComfortableWindowBounds()
    {
        Rect workArea = SystemParameters.WorkArea;

        // Keep window compact (~76-78% max of work area) so it never looks oversized on scaled DPI displays
        double targetWidth = Math.Min(1060, Math.Floor(workArea.Width * 0.78));
        double targetHeight = Math.Min(650, Math.Floor(workArea.Height * 0.76));

        Width = Math.Max(MinWidth, Math.Min(targetWidth, workArea.Width - 40));
        Height = Math.Max(MinHeight, Math.Min(targetHeight, workArea.Height - 60));

        // Center horizontally and place comfortably below top screen edge (slightly lower than geometric center)
        double freeHorizontal = Math.Max(0, workArea.Width - Width);
        double freeVertical = Math.Max(0, workArea.Height - Height);

        Left = workArea.Left + Math.Round(freeHorizontal * 0.50);
        Top = workArea.Top + Math.Round(Math.Max(Math.Min(72, freeVertical * 0.50), freeVertical * 0.56));
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Setup Windows message hook for instant USB/SD card hot-swap detection
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            _hwndSource = source;
            _hwndSource.AddHook(HwndMessageHook);
        }

        await _viewModel.InitializeAsync();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _hwndSource?.RemoveHook(HwndMessageHook);
    }

    private IntPtr HwndMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE)
        {
            int eventCode = wParam.ToInt32();
            if (eventCode == DBT_DEVICEARRIVAL || eventCode == DBT_DEVICEREMOVECOMPLETE)
            {
                // Immediate hot-swap media refresh
                Dispatcher.InvokeAsync(async () =>
                {
                    await _viewModel.RefreshDevicesAsync(isBackground: false);
                });
            }
        }

        return IntPtr.Zero;
    }
}
