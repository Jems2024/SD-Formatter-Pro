using System.Windows;
using SDFormatterPro.ViewModels;

namespace SDFormatterPro.Views;

public partial class HistoryDialog : Window
{
    public HistoryDialog(HistoryViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
