using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DubStemMix.App.Controls;

/// <summary>A drawn console knob: arc for the value, label and value text around it.</summary>
public sealed class KnobControl : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(KnobControl),
        new FrameworkPropertyMetadata(0d,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            null, CoerceValue));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(KnobControl),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(KnobControl),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(KnobControl),
        new FrameworkPropertyMetadata(Theme.Gold, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowLabelProperty = DependencyProperty.Register(
        nameof(ShowLabel), typeof(bool), typeof(KnobControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowValueProperty = DependencyProperty.Register(
        nameof(ShowValue), typeof(bool), typeof(KnobControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.Register(
        nameof(IsEmpty), typeof(bool), typeof(KnobControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _dragging;
    private double _startY;
    private double _startValue;

    /// <summary>Raised when the user lets go: the surface can re-arm soft takeover for this knob.</summary>
    public event EventHandler? ValueCommitted;

    public KnobControl()
    {
        Cursor = Cursors.Hand;
        Focusable = false;
        MinHeight = 42;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    public bool ShowLabel
    {
        get => (bool)GetValue(ShowLabelProperty);
        set => SetValue(ShowLabelProperty, value);
    }

    public bool ShowValue
    {
        get => (bool)GetValue(ShowValueProperty);
        set => SetValue(ShowValueProperty, value);
    }

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        set => SetValue(IsEmptyProperty, value);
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

        double labelHeight = ShowLabel && !IsEmpty ? 12 : 0;
        double valueHeight = ShowValue && !IsEmpty ? 13 : 0;
        double diameter = Math.Max(12, Math.Min(width - 10, height - labelHeight - valueHeight - 4));
        double radius = diameter / 2;
        double cx = width / 2;
        double cy = labelHeight + 2 + radius;
        var center = new Point(cx, cy);

        if (IsEmpty)
        {
            drawingContext.DrawEllipse(null, new Pen(Theme.Border, 1), center, radius, radius);
            drawingContext.DrawEllipse(Theme.Panel, null, center, Math.Max(2, radius - 7), Math.Max(2, radius - 7));
            return;
        }

        var ring = new Pen(Theme.BorderBright, 1.2);
        drawingContext.DrawEllipse(null, ring, center, radius, radius);
        drawingContext.DrawEllipse(Theme.PanelAlt, null, center, Math.Max(2, radius - 2), Math.Max(2, radius - 2));

        double startAngle = 135;
        double sweep = 270 * Math.Clamp(Value, 0, 1);
        if (sweep > 0.2)
        {
            var accentPen = new Pen(Accent, Math.Max(2.4, radius * 0.16))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            drawingContext.DrawGeometry(null, accentPen, Arc(center, radius - 1.5, startAngle, sweep));
        }

        for (int tick = 0; tick <= 10; tick++)
        {
            double angle = startAngle + 270.0 * tick / 10;
            Point outer = PointAt(center, radius + 2.5, angle);
            Point inner = PointAt(center, radius - 1, angle);
            drawingContext.DrawLine(new Pen(Theme.Dim, 0.7), inner, outer);
        }

        Point knob = PointAt(center, radius * 0.62, startAngle + sweep);
        drawingContext.DrawLine(new Pen(Theme.Beige, Math.Max(1.5, radius * 0.09)),
            center, knob);
        drawingContext.DrawEllipse(Theme.Beige, null, center, Math.Max(1.5, radius * 0.11),
            Math.Max(1.5, radius * 0.11));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (ShowLabel && !string.IsNullOrWhiteSpace(Label))
        {
            DrawCentered(drawingContext, Label.ToUpperInvariant(), cx, 0, 8.6, Accent, dpi,
                FontWeights.SemiBold, width - 6);
        }

        if (ShowValue && !string.IsNullOrWhiteSpace(ValueText))
        {
            DrawCentered(drawingContext, ValueText, cx, height - valueHeight, 8.8, Theme.Text, dpi,
                FontWeights.Normal, width - 6);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsEmpty)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            Value = 0.5;
            e.Handled = true;
            return;
        }

        _dragging = true;
        _startY = e.GetPosition(this).Y;
        _startValue = Value;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging)
        {
            return;
        }

        double delta = (_startY - e.GetPosition(this).Y) / 130.0;
        Value = Math.Clamp(_startValue + delta, 0, 1);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();
            ValueCommitted?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false;
            ValueCommitted?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsEmpty)
        {
            return;
        }

        Value = Math.Clamp(Value + Math.Sign(e.Delta) * 0.02, 0, 1);
        e.Handled = true;
    }

    private static StreamGeometry Arc(Point center, double radius, double startAngle, double sweep)
    {
        Point start = PointAt(center, radius, startAngle);
        Point end = PointAt(center, radius, startAngle + sweep);
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.ArcTo(end, new Size(radius, radius), 0, sweep > 180,
                SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point PointAt(Point center, double radius, double degrees)
    {
        double radians = degrees * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
    }

    private static void DrawCentered(DrawingContext drawingContext, string text, double centerX, double top,
        double size, Brush brush, double dpi, FontWeight weight, double maxWidth)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, brush, dpi)
        {
            MaxTextWidth = Math.Max(10, maxWidth),
            Trimming = TextTrimming.CharacterEllipsis,
        };
        drawingContext.DrawText(formatted, new Point(centerX - formatted.Width / 2, top));
    }
}
