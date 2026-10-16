using System.Windows;
using System.Windows.Controls;

namespace SDFormatterPro.Controls;

public partial class SdCardGraphic : UserControl
{
    public static readonly DependencyProperty CapacityProperty =
        DependencyProperty.Register(
            nameof(Capacity),
            typeof(string),
            typeof(SdCardGraphic),
            new PropertyMetadata("64 GB", OnCapacityChanged));

    public static readonly DependencyProperty IsEmptySlotProperty =
        DependencyProperty.Register(
            nameof(IsEmptySlot),
            typeof(bool),
            typeof(SdCardGraphic),
            new PropertyMetadata(false, OnIsEmptySlotChanged));

    public string Capacity
    {
        get => (string)GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    public bool IsEmptySlot
    {
        get => (bool)GetValue(IsEmptySlotProperty);
        set => SetValue(IsEmptySlotProperty, value);
    }

    public SdCardGraphic()
    {
        InitializeComponent();
    }

    private static void OnCapacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SdCardGraphic ctrl)
        {
            ctrl.CapacityText.Text = e.NewValue?.ToString() ?? "0 GB";
        }
    }

    private static void OnIsEmptySlotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SdCardGraphic ctrl)
        {
            bool isEmpty = (bool)e.NewValue;
            ctrl.EmptySlotShape.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
            ctrl.ActiveCardGrid.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
