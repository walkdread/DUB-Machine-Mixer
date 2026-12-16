using System.Windows;
using System.Windows.Media;

namespace DubStemMix.App.Controls;

/// <summary>A segmented peak meter driven by a linear 0…1 peak.</summary>
public sealed class MeterControl : FrameworkElement
{
    private static readonly Brush BackgroundSegment = Freeze(Color.FromRgb(0x24, 0x2A, 0x21));
    private static readonly Brush Green = Freeze(Theme.MeterGreenColor);
    private static readonly Brush Yellow = Freeze(Color.FromRgb(0xE3, 0xC0, 0x5A));
    private static readonly Brush Red = Freeze(Color.FromRgb(0xE0, 0x6A, 0x4A));

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(MeterControl),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public MeterControl()
    {
        IsHitTestVisible = false;
        MinWidth = 4;
    }

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        const int segments = 24;
        double gap = 1;
        double segmentHeight = Math.Max(1, (height - gap * (segments - 1)) / segments);
        double normalized = Level <= 1e-6
            ? 0
            : Math.Clamp((20 * Math.Log10(Level) + 60) / 60, 0, 1);
        int lit = (int)Math.Round(normalized * segments);

        for (int index = 0; index < segments; index++)
        {
            double y = height - (index + 1) * segmentHeight - index * gap;
            Brush brush = BackgroundSegment;
            if (index < lit)
            {
                brush = index >= segments - 2 ? Red : index >= segments - 6 ? Yellow : Green;
            }

            drawingContext.DrawRectangle(brush, null, new Rect(0, y, width, segmentHeight));
        }
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
