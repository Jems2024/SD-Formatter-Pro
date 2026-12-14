using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SDFormatterPro.ViewModels;

namespace SDFormatterPro.Views;

public partial class MainWindow : Window
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly MainViewModel _viewModel;
    private HwndSource? _hwndSource;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        ApplyComfortableWindowBounds();

        _viewModel = viewModel;
        DataContext = _viewModel;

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

        SourceInitialized += MainWindow_SourceInitialized;
        StateChanged += MainWindow_StateChanged;
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private void ApplyComfortableWindowBounds()
    {
        Rect workArea = SystemParameters.WorkArea;

        // Balanced dimensions: tall enough so Resumen never needs a scrollbar, yet compact & airy on screen
        double targetWidth = Math.Min(1100, Math.Floor(workArea.Width * 0.80));
        double targetHeight = Math.Min(680, Math.Floor(workArea.Height * 0.82));

        Width = Math.Max(MinWidth, Math.Min(targetWidth, workArea.Width - 36));
        Height = Math.Max(MinHeight, Math.Min(targetHeight, workArea.Height - 48));

        double freeHorizontal = Math.Max(0, workArea.Width - Width);
        double freeVertical = Math.Max(0, workArea.Height - Height);

        Left = workArea.Left + Math.Round(freeHorizontal * 0.50);
        Top = workArea.Top + Math.Round(Math.Max(Math.Min(64, freeVertical * 0.50), freeVertical * 0.55));
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                // Request native Windows 11 DWM rounded corners & shadow on WindowChrome window
                int preference = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
            }
        }
        catch
        {
            // Harmlessly ignored on older Windows 10 builds
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        // Prevent borderless WindowChrome from clipping 7px into monitor edges when maximized
        RootWindowContainer.Padding = WindowState == WindowState.Maximized
            ? new Thickness(28, 18, 28, 24)
            : new Thickness(22, 12, 22, 18);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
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

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseWindowClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private IntPtr HwndMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE)
        {
            int eventCode = wParam.ToInt32();
            if (eventCode == DBT_DEVICEARRIVAL || eventCode == DBT_DEVICEREMOVECOMPLETE)
            {
                // Coalesce multi-slot USB hub events cleanly via debounced refresh
                Dispatcher.InvokeAsync(() => _viewModel.RequestHardwareRefreshDebounced());
            }
        }

        return IntPtr.Zero;
    }
}
