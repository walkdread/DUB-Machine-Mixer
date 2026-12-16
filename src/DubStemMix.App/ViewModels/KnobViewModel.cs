using System.Globalization;
using System.Windows.Media;
using DubStemMix.Core.Models;

namespace DubStemMix.App.ViewModels;

/// <summary>One physical knob of a strip on the current page. Values are normalized 0…1.</summary>
public sealed class KnobViewModel : ObservableObject
{
    private readonly Action<KnobViewModel, double>? _changed;
    private readonly Action<KnobViewModel>? _released;
    private double _value;

    public KnobViewModel(int strip, int row, FXParameter? parameter, bool isSend, Brush accent,
        Action<KnobViewModel, double>? changed = null, Action<KnobViewModel>? released = null,
        string? labelOverride = null)
    {
        Strip = strip;
        Row = row;
        Parameter = parameter;
        IsSend = isSend;
        Accent = accent;
        _changed = changed;
        _released = released;
        IsEmpty = parameter is null && !isSend;
        Label = labelOverride ?? (parameter is { } fx ? fx.Label() : isSend ? SendLabel(row) : string.Empty);
        _value = 0;
        ValueText = parameter is { } p ? p.Display(0) : string.Empty;
    }

    public int Strip { get; }
    public int Row { get; }
    public FXParameter? Parameter { get; }
    public bool IsSend { get; }
    public bool IsEmpty { get; }
    public string Label { get; }
    public Brush Accent { get; }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(clamped - _value) < 0.000001)
            {
                return;
            }

            _value = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueText));
            _changed?.Invoke(this, clamped);
        }
    }

    public string ValueText { get; private set; }

    public void SetValueSilent(double value)
    {
        double clamped = Math.Clamp(value, 0, 1);
        if (Math.Abs(clamped - _value) < 0.000001)
        {
            return;
        }

        _value = clamped;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
    }

    public void Release() => _released?.Invoke(this);

    public void RefreshText()
    {
        ValueText = Parameter is { } p
            ? p.Display(_value)
            : IsEmpty ? string.Empty : Math.Round(_value * 100).ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(ValueText));
    }

    private static string SendLabel(int row) => row switch
    {
        0 => "DLY",
        1 => "REV",
        _ => "PHS",
    };
}
