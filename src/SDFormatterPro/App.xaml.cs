using System;
using System.Windows;
using SDFormatterPro.Services;
using SDFormatterPro.ViewModels;
using SDFormatterPro.Views;

namespace SDFormatterPro;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Initialize Core Infrastructure
            var logger = new LoggingService();
            logger.Info("=== SD Formatter Pro Application Starting ===");

            var historyService = new HistoryService();
            var settingsService = new AppSettingsService();

            // Initialize Domain & Hardware Services
            var safetyValidator = new SafetyValidationService(logger);
            var deviceDetector = new DeviceDetectionService(safetyValidator, logger);
            var formattingService = new FormattingService(safetyValidator, deviceDetector, logger, historyService);

            // Initialize ViewModels & Views
            var mainViewModel = new MainViewModel(
                deviceDetector,
                safetyValidator,
                formattingService,
                settingsService,
                historyService,
                logger);

            var mainWindow = new MainWindow(mainViewModel);
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Error crítico al iniciar SD Formatter Pro:\n\n{ex.Message}\n\n{ex.StackTrace}",
                "SD Formatter Pro - Error de inicio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
