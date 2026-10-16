using System.Windows;
using SDFormatterPro.ViewModels;

namespace SDFormatterPro.Views;

public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog(ConfirmationDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
