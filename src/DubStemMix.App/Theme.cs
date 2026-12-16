using System.Windows.Media;

namespace DubStemMix.App;

/// <summary>The console palette: one place for every colour the screen and the view models share.</summary>
public static class Theme
{
    public static readonly Color BackgroundColor = Color.FromRgb(0x0D, 0x0D, 0x0C);
    public static readonly Color SidebarColor = Color.FromRgb(0x0A, 0x0A, 0x09);
    public static readonly Color PanelColor = Color.FromRgb(0x14, 0x14, 0x12);
    public static readonly Color PanelAltColor = Color.FromRgb(0x19, 0x19, 0x16);
    public static readonly Color BorderColor = Color.FromRgb(0x2B, 0x2B, 0x26);
    public static readonly Color BorderBrightColor = Color.FromRgb(0x3A, 0x3A, 0x33);
    public static readonly Color TextColor = Color.FromRgb(0xEE, 0xEA, 0xDF);
    public static readonly Color MutedColor = Color.FromRgb(0x96, 0x91, 0x87);
    public static readonly Color DimColor = Color.FromRgb(0x5D, 0x5A, 0x52);
    public static readonly Color GoldColor = Color.FromRgb(0xE9, 0xB9, 0x49);
    public static readonly Color GoldDeepColor = Color.FromRgb(0xC2, 0x8A, 0x1F);
    public static readonly Color GreenColor = Color.FromRgb(0x8F, 0xBE, 0x5A);
    public static readonly Color GreenDeepColor = Color.FromRgb(0x5E, 0x8E, 0x35);
    public static readonly Color RedColor = Color.FromRgb(0xE0, 0x5A, 0x45);
    public static readonly Color BeigeColor = Color.FromRgb(0xE9, 0xE2, 0xC8);
    public static readonly Color MasterColor = Color.FromRgb(0xC9, 0xC5, 0xB8);
    public static readonly Color MeterGreenColor = Color.FromRgb(0xA6, 0xC9, 0x6C);

    public static readonly Brush Background = Frozen(BackgroundColor);
    public static readonly Brush Sidebar = Frozen(SidebarColor);
    public static readonly Brush Panel = Frozen(PanelColor);
    public static readonly Brush PanelAlt = Frozen(PanelAltColor);
    public static readonly Brush Border = Frozen(BorderColor);
    public static readonly Brush BorderBright = Frozen(BorderBrightColor);
    public static readonly Brush Text = Frozen(TextColor);
    public static readonly Brush Muted = Frozen(MutedColor);
    public static readonly Brush Dim = Frozen(DimColor);
    public static readonly Brush Gold = Frozen(GoldColor);
    public static readonly Brush GoldDeep = Frozen(GoldDeepColor);
    public static readonly Brush Green = Frozen(GreenColor);
    public static readonly Brush GreenDeep = Frozen(GreenDeepColor);
    public static readonly Brush Red = Frozen(RedColor);
    public static readonly Brush Beige = Frozen(BeigeColor);
    public static readonly Brush Master = Frozen(MasterColor);
    public static readonly Brush Transparent = Brushes.Transparent;
    public static readonly Brush DelayPanel = Frozen(Color.FromRgb(0x17, 0x15, 0x0E));
    public static readonly Brush ReverbPanel = Frozen(Color.FromRgb(0x0F, 0x15, 0x0D));
    public static readonly Brush PhaserPanel = Frozen(Color.FromRgb(0x17, 0x11, 0x10));
    public static readonly Brush InstrumentPanel = Frozen(Color.FromRgb(0x15, 0x13, 0x12));
    public static readonly Brush MasterPanel = Frozen(Color.FromRgb(0x15, 0x15, 0x13));

    public static Brush Accent(string key) => key switch
    {
        "gold" => Gold,
        "green" => Green,
        "red" => Red,
        "beige" => Beige,
        "master" => Master,
        _ => Muted,
    };

    public static Brush AccentDeep(string key) => key switch
    {
        "gold" => GoldDeep,
        "green" => GreenDeep,
        "red" => Frozen(Color.FromRgb(0x8F, 0x32, 0x28)),
        _ => Border,
    };

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
