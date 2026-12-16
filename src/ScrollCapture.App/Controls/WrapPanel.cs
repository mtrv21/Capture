using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ScrollCapture.App.Controls;

/// <summary>
/// Lightweight WinUI 3 WrapPanel that flows children onto multiple rows when available width is constrained.
/// </summary>
public sealed class WrapPanel : Panel
{
    public static readonly DependencyProperty HorizontalSpacingProperty =
        DependencyProperty.Register(nameof(HorizontalSpacing), typeof(double), typeof(WrapPanel),
            new PropertyMetadata(8.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty VerticalSpacingProperty =
        DependencyProperty.Register(nameof(VerticalSpacing), typeof(double), typeof(WrapPanel),
            new PropertyMetadata(8.0, OnLayoutPropertyChanged));

    public double HorizontalSpacing
    {
        get => (double)GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => (double)GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WrapPanel panel)
        {
            panel.InvalidateMeasure();
            panel.InvalidateArrange();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double maxWidth = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
        double currentX = 0;
        double currentY = 0;
        double lineHeight = 0;
        double totalWidth = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
                continue;

            child.Measure(new Size(maxWidth, double.PositiveInfinity));
            var desired = child.DesiredSize;

            double neededWidth = currentX > 0 ? HorizontalSpacing + desired.Width : desired.Width;
            if (currentX > 0 && currentX + neededWidth > maxWidth)
            {
                totalWidth = Math.Max(totalWidth, currentX);
                currentX = desired.Width;
                currentY += lineHeight + VerticalSpacing;
                lineHeight = desired.Height;
            }
            else
            {
                currentX += neededWidth;
                lineHeight = Math.Max(lineHeight, desired.Height);
            }
        }

        totalWidth = Math.Max(totalWidth, currentX);
        double totalHeight = currentY + lineHeight;
        return new Size(double.IsInfinity(availableSize.Width) ? totalWidth : Math.Min(availableSize.Width, totalWidth), totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double maxWidth = finalSize.Width;
        double currentX = 0;
        double currentY = 0;
        double lineHeight = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
                continue;

            var desired = child.DesiredSize;
            double neededWidth = currentX > 0 ? HorizontalSpacing + desired.Width : desired.Width;

            if (currentX > 0 && currentX + neededWidth > maxWidth)
            {
                currentX = 0;
                currentY += lineHeight + VerticalSpacing;
                lineHeight = 0;
            }

            double x = currentX > 0 ? currentX + HorizontalSpacing : 0;
            child.Arrange(new Rect(x, currentY, desired.Width, desired.Height));
            currentX = x + desired.Width;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }

        return finalSize;
    }
}
