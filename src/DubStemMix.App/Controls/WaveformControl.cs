using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DubStemMix.App.Controls;

/// <summary>The song waveform; clicking it seeks. Peaks are linear 0…1 buckets.</summary>
public sealed class WaveformControl : FrameworkElement
{
    private static readonly Pen CentrePen = FrozenPen(Color.FromRgb(0x31, 0x31, 0x2B), 0.8);
    private static readonly Pen PlayedPen = FrozenPen(Theme.GoldDeepColor, 1);
    private static readonly Pen UnplayedPen = FrozenPen(Color.FromRgb(0x87, 0x82, 0x75), 1);
    private static readonly Pen PlayheadPen = FrozenPen(Theme.GoldColor, 1.6);

    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(
        nameof(Peaks), typeof(float[]), typeof(WaveformControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(WaveformControl),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public WaveformControl()
    {
        Cursor = Cursors.Hand;
        MinHeight = 40;
    }

    public event Action<double>? SeekRequested;

    public float[]? Peaks
    {
        get => (float[]?)GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        var background = new Rect(0, 0, width, height);
        drawingContext.DrawRoundedRectangle(Theme.Panel, new Pen(Theme.Border, 0.8), background, 4, 4);
        double mid = height / 2;
        drawingContext.DrawLine(CentrePen, new Point(6, mid), new Point(width - 6, mid));

        float[]? peaks = Peaks;
        double progress = Math.Clamp(Progress, 0, 1);
        if (peaks is { Length: > 1 })
        {
            double inner = width - 12;
            double amplitude = (height - 12) / 2;
            int count = Math.Min((int)inner, peaks.Length);
            double step = inner / count;
            for (int i = 0; i < count; i++)
            {
                int source = Math.Clamp((int)((long)i * peaks.Length / count), 0, peaks.Length - 1);
                double peak = Math.Clamp(peaks[source], 0, 1);
                if (peak < 0.003)
                {
                    continue;
                }

                double x = 6 + i * step;
                Pen pen = x / inner <= progress ? PlayedPen : UnplayedPen;
                drawingContext.DrawLine(pen, new Point(x, mid - peak * amplitude),
                    new Point(x, mid + peak * amplitude));
            }
        }

        double playheadX = 6 + Math.Clamp(progress, 0, 1) * (width - 12);
        drawingContext.DrawLine(PlayheadPen, new Point(playheadX, 4), new Point(playheadX, height - 4));
        drawingContext.DrawEllipse(Theme.Gold, null, new Point(playheadX, 4), 2.2, 2.2);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        double fraction = Math.Clamp((e.GetPosition(this).X - 6) / Math.Max(1, ActualWidth - 12), 0, 1);
        SeekRequested?.Invoke(fraction);
        e.Handled = true;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(new SolidColorBrush(color), thickness);
        pen.Freeze();
        return pen;
    }
}
