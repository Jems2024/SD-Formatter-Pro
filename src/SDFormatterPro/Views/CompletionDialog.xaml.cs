using System.Windows;
using SDFormatterPro.ViewModels;

namespace SDFormatterPro.Views;

public partial class CompletionDialog : Window
{
    public CompletionDialog(CompletionDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
