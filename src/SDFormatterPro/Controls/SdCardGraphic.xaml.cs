using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using SDFormatterPro.Models;

namespace SDFormatterPro.Controls;

public partial class SdCardGraphic : UserControl
{
    private const double MaxFillHeight = 70.0; // Matches inner label window height (120 - 40 - 10)
    private bool _isSpinning;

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
            new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty JobStatusProperty =
        DependencyProperty.Register(
            nameof(JobStatus),
            typeof(FormatJobStatus),
            typeof(SdCardGraphic),
            new PropertyMetadata(FormatJobStatus.Idle, OnVisualStateChanged));

    public static readonly DependencyProperty ProgressPercentageProperty =
        DependencyProperty.Register(
            nameof(ProgressPercentage),
            typeof(double),
            typeof(SdCardGraphic),
            new PropertyMetadata(0.0, OnVisualStateChanged));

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

    public FormatJobStatus JobStatus
    {
        get => (FormatJobStatus)GetValue(JobStatusProperty);
        set => SetValue(JobStatusProperty, value);
    }

    public double ProgressPercentage
    {
        get => (double)GetValue(ProgressPercentageProperty);
        set => SetValue(ProgressPercentageProperty, value);
    }

    public SdCardGraphic()
    {
        InitializeComponent();
        UpdateVisualState();
    }

    private static void OnCapacityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SdCardGraphic ctrl)
        {
            ctrl.CapacityText.Text = e.NewValue?.ToString() ?? "0 GB";
        }
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SdCardGraphic ctrl)
        {
            ctrl.UpdateVisualState();
        }
    }

    private void UpdateVisualState()
    {
        bool isEmpty = IsEmptySlot;
        EmptySlotShape.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        ActiveCardGrid.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;

        if (isEmpty)
        {
            StopSpinner();
            return;
        }

        bool isActive = JobStatus == FormatJobStatus.Queued ||
                        JobStatus == FormatJobStatus.Preparing ||
                        JobStatus == FormatJobStatus.Formatting ||
                        JobStatus == FormatJobStatus.Verifying;

        bool isCompleted = JobStatus == FormatJobStatus.Completed;
        bool isError = JobStatus == FormatJobStatus.Failed || JobStatus == FormatJobStatus.Disconnected;

        IdleLabelContent.Visibility = (!isActive && !isCompleted && !isError) ? Visibility.Visible : Visibility.Collapsed;
        FormattingOverlay.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
        CompletedOverlay.Visibility = isCompleted ? Visibility.Visible : Visibility.Collapsed;
        ErrorOverlay.Visibility = isError ? Visibility.Visible : Visibility.Collapsed;

        if (isActive)
        {
            double clamped = Math.Clamp(ProgressPercentage, 0.0, 100.0);
            double targetHeight = (clamped / 100.0) * MaxFillHeight;

            // Smooth 60 FPS Apple-style cubic ease-out fill transition
            var fillAnim = new DoubleAnimation
            {
                To = targetHeight,
                Duration = TimeSpan.FromMilliseconds(260),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            ProgressFillBar.BeginAnimation(HeightProperty, fillAnim);

            IconProgressText.Text = JobStatus == FormatJobStatus.Queued
                ? "Cola"
                : $"{Math.Round(clamped)}%";

            StartSpinner();
        }
        else
        {
            ProgressFillBar.BeginAnimation(HeightProperty, null);
            ProgressFillBar.Height = 0;
            StopSpinner();
        }
    }

    private void StartSpinner()
    {
        if (_isSpinning) return;
        if (Resources["SpinStoryboard"] is Storyboard sb)
        {
            sb.Begin(this, true);
            _isSpinning = true;
        }
    }

    private void StopSpinner()
    {
        if (!_isSpinning) return;
        if (Resources["SpinStoryboard"] is Storyboard sb)
        {
            sb.Stop(this);
            _isSpinning = false;
        }
    }
}
