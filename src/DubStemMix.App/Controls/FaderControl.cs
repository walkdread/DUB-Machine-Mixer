using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DubStemMix.App.Controls;

/// <summary>A vertical console fader with a wide cap and tick marks.</summary>
public sealed class FaderControl : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(FaderControl),
        new FrameworkPropertyMetadata(0.8,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            null, CoerceValue));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(FaderControl),
        new FrameworkPropertyMetadata(Theme.Beige, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _dragging;

    public FaderControl()
    {
        Cursor = Cursors.Hand;
        MinHeight = 70;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    private static object CoerceValue(DependencyObject d, object baseValue) =>
        Math.Clamp((double)baseValue, 0, 1);

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        const double top = 9;
        const double bottom = 9;
        double trackHeight = Math.Max(10, height - top - bottom);
        double cx = width / 2;
        var track = new Rect(cx - 2, top, 4, trackHeight);
        drawingContext.DrawRoundedRectangle(Theme.PanelAlt, new Pen(Theme.BorderBright, 0.8), track, 2, 2);

        var tickPen = new Pen(Theme.Border, 0.8);
        for (int i = 0; i <= 8; i++)
        {
            double y = top + trackHeight * (1 - i / 8.0);
            double length = i % 2 == 0 ? 4 : 2.5;
            drawingContext.DrawLine(tickPen, new Point(cx + 5, y), new Point(cx + 5 + length, y));
            drawingContext.DrawLine(tickPen, new Point(cx - 5, y), new Point(cx - 5 - length, y));
        }

        double clamped = Math.Clamp(Value, 0, 1);
        double capY = top + trackHeight * (1 - clamped);
        double capWidth = Math.Min(width - 4, 30);
        double capHeight = 13;
        var cap = new Rect(cx - capWidth / 2, capY - capHeight / 2, capWidth, capHeight);
        drawingContext.DrawRoundedRectangle(Theme.Beige, new Pen(Theme.BorderBright, 0.6), cap, 2, 2);
        drawingContext.DrawLine(new Pen(Accent, 1.4),
            new Point(cap.Left + 4, cap.Bottom - 2.5),
            new Point(cap.Right - 4, cap.Bottom - 2.5));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragging = true;
        CaptureMouse();
        UpdateFromMouse(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            UpdateFromMouse(e.GetPosition(this).Y);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragging = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Value = Math.Clamp(Value + Math.Sign(e.Delta) * 0.02, 0, 1);
        e.Handled = true;
    }

    private void UpdateFromMouse(double y)
    {
        double trackHeight = Math.Max(10, ActualHeight - 18);
        Value = Math.Clamp(1 - (y - 9) / trackHeight, 0, 1);
    }
}
