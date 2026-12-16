using System.Windows.Media;

namespace DubStemMix.App.ViewModels;

public enum PadKind
{
    Toggle,
    Momentary,
    Selector,
    Empty,
}

/// <summary>A button under the knobs: a latch, a held gesture or a value selector.</summary>
public sealed class PadButtonViewModel : ObservableObject
{
    private readonly Action? _pressed;
    private readonly Action? _released;
    private string _label = string.Empty;
    private bool _isActive;
    private bool _isDanger;
    private PadKind _kind = PadKind.Toggle;

    public PadButtonViewModel(string label, PadKind kind, Action? pressed = null, Action? released = null,
        bool danger = false)
    {
        _label = label;
        _kind = kind;
        _pressed = pressed;
        _released = released;
        _isDanger = danger;
    }

    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsDanger
    {
        get => _isDanger;
        set => SetProperty(ref _isDanger, value);
    }

    public PadKind Kind
    {
        get => _kind;
        set
        {
            if (!SetProperty(ref _kind, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsSelector));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsMomentary));
        }
    }

    public bool IsSelector => Kind == PadKind.Selector;
    public bool IsEmpty => Kind == PadKind.Empty;
    public bool IsMomentary => Kind == PadKind.Momentary;

    public Brush ActiveBrush { get; set; } = Theme.Gold;

    public void Press()
    {
        if (Kind == PadKind.Empty)
        {
            return;
        }

        _pressed?.Invoke();
        if (Kind == PadKind.Momentary)
        {
            IsActive = true;
        }
    }

    public void Release()
    {
        if (Kind == PadKind.Momentary)
        {
            _released?.Invoke();
            IsActive = false;
        }
    }
}
