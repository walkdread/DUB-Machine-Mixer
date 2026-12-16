using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using DubStemMix.Core.Audio;
using DubStemMix.Core.Control;
using DubStemMix.Core.Models;

namespace DubStemMix.App.ViewModels;

/// <summary>The screen version of one console strip: its knobs, buttons, fader, meter and footer.</summary>
public sealed class StripViewModel : ObservableObject
{
    private static readonly string[] FxHeaders =
        ["DELAY", "DELAY", "REVERB", "REVERB", "PHASER", "PHASER", "RETURNS", "ROUTING"];

    private static readonly string[] MasterHeaders =
        ["BIG KNOB", "KILLS", "DUBPLATE", "DELAY+", "", "", "", ""];

    private readonly MainViewModel _owner;
    private PadButtonViewModel _pad1 = new("", PadKind.Empty);
    private PadButtonViewModel _pad2 = new("", PadKind.Empty);
    private PadButtonViewModel _pad3 = new("", PadKind.Empty);
    private string _padMode = string.Empty;
    private bool _updating;
    private string _headerTitle = string.Empty;
    private string _headerSubtitle = string.Empty;
    private string _footerTitle = string.Empty;
    private string _footerDetail = string.Empty;
    private double _faderValue;
    private double _meterLevel;
    private bool _isSelected;
    private bool _isLoaded;
    private string _faderText = string.Empty;

    public StripViewModel(MainViewModel owner, int index)
    {
        _owner = owner;
        Index = index;
        SelectCommand = new RelayCommand(() => _owner.SelectStrip(Index));
        LoadStemCommand = new RelayCommand(RequestLoadStem);
        RenameStemCommand = new RelayCommand(RequestRename);
        ClearStemCommand = new RelayCommand(RequestClearStem);
        ToggleMuteCommand = new RelayCommand(() => _owner.ToggleMuteOrSolo(Index));
        ToggleThrowCommand = new RelayCommand(() => _owner.ToggleThrow(Index));
        ToggleKeepCommand = new RelayCommand(() => _owner.ToggleKeep(Index));
    }

    public int Index { get; }
    public string Number => (Index + 1).ToString(CultureInfo.InvariantCulture);
    public StemTrack? Track { get; set; }
    public ObservableCollection<KnobViewModel> Knobs { get; } = [];
    public ICommand SelectCommand { get; }
    public ICommand LoadStemCommand { get; }
    public ICommand RenameStemCommand { get; }
    public ICommand ClearStemCommand { get; }
    public ICommand ToggleMuteCommand { get; }
    public ICommand ToggleThrowCommand { get; }
    public ICommand ToggleKeepCommand { get; }

    public bool IsEffect => Index is 6 or 7;
    public bool IsEffectReturn => IsEffect;
    public bool IsInstrument => Index is 4 or 5 && Track is null;
    public bool ShowInSession => Index < 6;
    public bool CanEditStem => Index < 6;
    public string StemName => IsEffect
        ? Index == 6 ? "DLY RETURN" : "REV RETURN"
        : IsInstrument ? Index == 4 ? "SIREN" : "SYNDRUM" : _owner.State.Strips[Index].Name;
    public string StemDetail => Track is not null
        ? Path.GetFileName(Track.Path)
        : IsEffect ? "effect return" : IsInstrument ? "instrument" : "empty";
    public MainViewModel Owner => _owner;
    public Brush PanelBrush => Index switch
    {
        6 => Theme.DelayPanel,
        7 => Theme.ReverbPanel,
        _ when IsInstrument => Theme.InstrumentPanel,
        _ => Theme.Panel,
    };
    public Brush Accent => Index switch
    {
        6 => Theme.Gold,
        7 => Theme.Green,
        _ when IsInstrument => Theme.Red,
        _ => Theme.Beige,
    };

    public Brush FaderAccent => IsEffect
        ? Index == 6 ? Theme.Gold : Theme.Green
        : IsInstrument ? Theme.Red : Theme.Beige;

    public PadButtonViewModel Pad1
    {
        get => _pad1;
        private set => SetProperty(ref _pad1, value);
    }

    public PadButtonViewModel Pad2
    {
        get => _pad2;
        private set => SetProperty(ref _pad2, value);
    }

    public PadButtonViewModel Pad3
    {
        get => _pad3;
        private set => SetProperty(ref _pad3, value);
    }

    public string HeaderTitle
    {
        get => _headerTitle;
        private set => SetProperty(ref _headerTitle, value);
    }

    public string HeaderSubtitle
    {
        get => _headerSubtitle;
        private set => SetProperty(ref _headerSubtitle, value);
    }

    public string FooterTitle
    {
        get => _footerTitle;
        private set => SetProperty(ref _footerTitle, value);
    }

    public string FooterDetail
    {
        get => _footerDetail;
        private set => SetProperty(ref _footerDetail, value);
    }

    public string FaderText
    {
        get => _faderText;
        private set => SetProperty(ref _faderText, value);
    }

    public double FaderValue
    {
        get => _faderValue;
        set
        {
            if (_updating || Math.Abs(value - _faderValue) < 0.000001)
            {
                return;
            }

            _faderValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FaderText));
            _owner.SetFaderFromUi(Index, value);
        }
    }

    public double MeterLevel
    {
        get => _meterLevel;
        set
        {
            if (SetProperty(ref _meterLevel, Math.Clamp(value, 0, 1)))
            {
                OnPropertyChanged(nameof(MeterText));
            }
        }
    }

    public string MeterText => MeterLevel < 0.001
        ? "−∞"
        : (20 * Math.Log10(MeterLevel)).ToString("0", CultureInfo.InvariantCulture);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(StripBorder));
            }
        }
    }

    public Brush StripBorder => IsSelected ? Theme.Gold : Theme.Border;

    public bool IsLoaded
    {
        get => _isLoaded;
        private set => SetProperty(ref _isLoaded, value);
    }

    public void ApplyPage()
    {
        BuildKnobs();
        EnsurePads();
        Refresh();
    }

    public void RequestLoadStem() => _owner.LoadStemDialog(Index);
    public void RequestClearStem() => _owner.ClearStrip(Index);
    public void RequestRename() => _owner.RenameStrip(Index);
    public void DropFiles(IEnumerable<string> files) => _ = _owner.LoadStemFilesAsync(Index, files);

    public void Refresh()
    {
        _updating = true;
        try
        {
            MixSnapshot snapshot = _owner.Snapshot;
            StripSnapshot strip = snapshot.Strips[Index];

            IsLoaded = Track is not null;
            OnPropertyChanged(nameof(IsInstrument));
            OnPropertyChanged(nameof(IsLoaded));
            OnPropertyChanged(nameof(PanelBrush));
            OnPropertyChanged(nameof(Accent));
            OnPropertyChanged(nameof(FaderAccent));
            HeaderTitle = _owner.State.Page switch
            {
                ConsolePage.Mix => Index switch
                {
                    6 => "DELAY",
                    7 => "SPACE",
                    _ when IsInstrument => Index == 4 ? "SIREN" : "SYNDRUM",
                    _ => _owner.State.Strips[Index].Name,
                },
                ConsolePage.Fx => FxHeaders[Index],
                _ => MasterHeaders[Index],
            };

            HeaderSubtitle = _owner.State.Page switch
            {
                ConsolePage.Mix => IsEffect ? "RETURN" : IsInstrument ? "INSTRUMENT" : Track is not null ? "STEM" : "EMPTY",
                _ => Track is not null ? _owner.State.Strips[Index].Name
                    : IsEffect ? "RETURN" : IsInstrument ? "INSTRUMENT" : "EMPTY",
            };
            OnPropertyChanged(nameof(StemName));
            OnPropertyChanged(nameof(StemDetail));

            EnsurePads();
            RefreshPads();
            RefreshFooter();

            double fader = Index switch
            {
                6 => snapshot.FxValue(FXParameter.delayReturn),
                7 => snapshot.FxValue(FXParameter.reverbReturn),
                _ => strip.Fader,
            };
            if (Math.Abs(fader - _faderValue) > 0.000001)
            {
                _faderValue = fader;
                OnPropertyChanged(nameof(FaderValue));
            }

            FaderText = Index switch
            {
                6 => FXParameter.delayReturn.Display(snapshot.FxValue(FXParameter.delayReturn)),
                7 => FXParameter.reverbReturn.Display(snapshot.FxValue(FXParameter.reverbReturn)),
                _ => $"{Math.Round(fader * 100)}",
            };
        }
        finally
        {
            _updating = false;
        }
    }

    public void RefreshKnobs()
    {
        foreach (KnobViewModel knob in Knobs)
        {
            double value = knob.Parameter is { } parameter
                ? _owner.State.GetFx(parameter)
                : knob.Row switch
                {
                    0 => _owner.State.Strips[Index].SendDelay,
                    1 => _owner.State.Strips[Index].SendReverb,
                    _ => _owner.State.Strips[Index].SendBus3,
                };
            knob.SetValueSilent(value);
            knob.RefreshText();
        }
    }

    public void RefreshMeters()
    {
        MeterLevel = IsEffect
            ? _owner.Engine.BusPeaks[Index - 6]
            : _owner.Engine.StripPeaks[Index];
    }

    private void BuildKnobs()
    {
        Knobs.Clear();
        for (int row = 0; row < 3; row++)
        {
            FXParameter? parameter = _owner.State.Page switch
            {
                ConsolePage.Fx => FXParameterExtensions.Layout[Index][row],
                ConsolePage.Master => FXParameterExtensions.MasterLayout[Index][row],
                _ => MixParameter(row),
            };
            bool isSend = _owner.State.Page == ConsolePage.Mix && Index < 6 && parameter is null && !IsInstrument;
            string? label = _owner.State.Page == ConsolePage.Mix && Index == 6
                ? row switch { 0 => "DLY SPEED", 1 => "DLY FB", _ => "REV LEN" }
                : null;
            Knobs.Add(new KnobViewModel(Index, row, parameter, isSend, AccentFor(parameter, row), OnKnobChanged,
                OnKnobReleased, label));
        }

        RefreshKnobs();
    }

    private FXParameter? MixParameter(int row)
    {
        if (Index >= 6)
        {
            return FXParameterExtensions.EffectStripLayout[Index - 6][row];
        }

        if (IsInstrument)
        {
            return FXParameterExtensions.InstrumentLayout[Index - 4][row];
        }

        return null;
    }

    private Brush AccentFor(FXParameter? parameter, int row)
    {
        if (parameter is { } value)
        {
            return value.Bus() switch
            {
                SendBus.delay => Theme.Gold,
                SendBus.reverb => Theme.Green,
                SendBus.bus3 => Theme.Red,
                _ => value is FXParameter.delayHeads or FXParameter.dubplate ? Theme.Gold : Theme.Beige,
            };
        }

        if (IsInstrument)
        {
            return Theme.Red;
        }

        return row switch
        {
            0 => Theme.Gold,
            1 => Theme.Green,
            _ => Theme.Red,
        };
    }

    private void OnKnobChanged(KnobViewModel knob, double value)
    {
        if (knob.Parameter is { } parameter)
        {
            _owner.State.SetFx(parameter, value);
        }
        else if (knob.IsSend)
        {
            SendBus bus = knob.Row switch
            {
                0 => SendBus.delay,
                1 => SendBus.reverb,
                _ => SendBus.bus3,
            };
            _owner.State.SetSend(Index, bus, value);
        }

        _owner.Controller.ReleaseKnob(Index, knob.Row);
        _owner.AfterUiEdit(markDirty: knob.Parameter is not null);
    }

    private void OnKnobReleased(KnobViewModel knob) => _owner.Controller.ReleaseKnob(Index, knob.Row);

    private void EnsurePads()
    {
        string mode = IsEffect ? $"effect{Index}" : IsInstrument ? $"instrument{Index}" : "channel";
        if (mode == _padMode)
        {
            return;
        }

        _padMode = mode;
        if (IsEffect && Index == 6)
        {
            Pad1 = new PadButtonViewModel("HOLD", PadKind.Momentary,
                () => _owner.SetEffectGesture(EffectGesture.Hold, true),
                () => _owner.SetEffectGesture(EffectGesture.Hold, false));
            Pad2 = new PadButtonViewModel("×2", PadKind.Momentary,
                () => _owner.SetEffectGesture(EffectGesture.Double, true),
                () => _owner.SetEffectGesture(EffectGesture.Double, false));
            Pad3 = new PadButtonViewModel(string.Empty, PadKind.Empty);
        }
        else if (IsEffect)
        {
            Pad1 = new PadButtonViewModel("FX ONLY", PadKind.Momentary,
                () => _owner.SetEffectGesture(EffectGesture.FxOnly, true),
                () => _owner.SetEffectGesture(EffectGesture.FxOnly, false));
            Pad2 = new PadButtonViewModel("TAPE STOP", PadKind.Momentary,
                () => _owner.SetEffectGesture(EffectGesture.TapeStop, true),
                () => _owner.SetEffectGesture(EffectGesture.TapeStop, false));
            Pad3 = new PadButtonViewModel(string.Empty, PadKind.Empty);
        }
        else if (IsInstrument && Index == 4)
        {
            Pad1 = new PadButtonViewModel("HOLD", PadKind.Momentary,
                () => _owner.SetInstrumentGesture(InstrumentGesture.Siren, true),
                () => _owner.SetInstrumentGesture(InstrumentGesture.Siren, false), danger: true);
            Pad2 = new PadButtonViewModel("RISE", PadKind.Momentary,
                () => _owner.SetInstrumentGesture(InstrumentGesture.Rise, true),
                () => _owner.SetInstrumentGesture(InstrumentGesture.Rise, false), danger: true);
            Pad3 = new PadButtonViewModel("SQUARE", PadKind.Selector, () => _owner.CycleSirenWave());
        }
        else if (IsInstrument)
        {
            Pad1 = new PadButtonViewModel("HIT", PadKind.Momentary,
                () => _owner.SetInstrumentGesture(InstrumentGesture.Hit, true),
                () => _owner.SetInstrumentGesture(InstrumentGesture.Hit, false), danger: true);
            Pad2 = new PadButtonViewModel("ROLL", PadKind.Momentary,
                () => _owner.SetInstrumentGesture(InstrumentGesture.Roll, true),
                () => _owner.SetInstrumentGesture(InstrumentGesture.Roll, false), danger: true);
            Pad3 = new PadButtonViewModel("1/16", PadKind.Selector, () => _owner.CycleSyndrumRoll());
        }
        else
        {
            Pad1 = new PadButtonViewModel("MUTE", PadKind.Toggle, () => _owner.ToggleMuteOrSolo(Index));
            Pad2 = new PadButtonViewModel("THROW", PadKind.Toggle, () => _owner.ToggleThrow(Index));
            Pad3 = new PadButtonViewModel("KEEP", PadKind.Toggle, () => _owner.ToggleKeep(Index));
        }

        Pad1.ActiveBrush = IsInstrument ? Theme.Red : Accent;
        Pad2.ActiveBrush = IsInstrument ? Theme.Red : IsEffect ? Accent : Theme.Gold;
        Pad3.ActiveBrush = IsInstrument ? Theme.Red : Accent;

        OnPropertyChanged(nameof(Pad1));
        OnPropertyChanged(nameof(Pad2));
        OnPropertyChanged(nameof(Pad3));
    }

    private void RefreshPads()
    {
        MixState state = _owner.State;
        SurfaceController controller = _owner.Controller;

        if (IsEffect && Index == 6)
        {
            Pad1.IsActive = controller.Holding;
            Pad2.IsActive = controller.Doubling;
            return;
        }

        if (IsEffect)
        {
            Pad1.IsActive = controller.FxOnly;
            Pad2.IsActive = controller.TapeStopping;
            return;
        }

        if (IsInstrument && Index == 4)
        {
            Pad1.IsActive = controller.SirenGate;
            Pad2.IsActive = controller.SirenRise;
            Pad3.Label = FXParameter.sirenWave.Display(state.GetFx(FXParameter.sirenWave));
            return;
        }

        if (IsInstrument)
        {
            Pad1.IsActive = controller.InstrumentGestures.Contains(InstrumentGesture.Hit);
            Pad2.IsActive = controller.SyndrumRoll;
            Pad3.Label = FXParameter.syndrumRoll.Display(state.GetFx(FXParameter.syndrumRoll));
            return;
        }

        bool solo = state.Strips[Index].Solo;
        Pad1.Label = solo ? "SOLO" : "MUTE";
        Pad1.IsActive = state.Strips[Index].Mute || solo;
        Pad2.IsActive = state.Strips[Index].Throw;
        Pad3.IsActive = state.Strips[Index].Keep;
    }

    private void RefreshFooter()
    {
        MixSnapshot snapshot = _owner.Snapshot;
        if (IsEffect)
        {
            FooterTitle = Index == 6 ? "DLY RETURN" : "REV RETURN";
            FXParameter parameter = Index == 6 ? FXParameter.delayReturn : FXParameter.reverbReturn;
            FooterDetail = $"{parameter.Display(snapshot.FxValue(parameter))} · return level";
        }
        else if (IsInstrument && Index == 4)
        {
            FooterTitle = "SIREN";
            FooterDetail = $"{FXParameter.sirenWave.Display(_owner.State.GetFx(FXParameter.sirenWave))} wave · or drop a stem";
        }
        else if (IsInstrument)
        {
            FooterTitle = "SYNDRUM";
            FooterDetail = $"roll {FXParameter.syndrumRoll.Display(_owner.State.GetFx(FXParameter.syndrumRoll))} · or drop a stem";
        }
        else if (Track is { } track)
        {
            FooterTitle = Path.GetFileName(track.Path);
            FooterDetail = $"{track.Name} · {track.Duration:0:00} s";
        }
        else
        {
            FooterTitle = "DROP A STEM";
            FooterDetail = "or right-click";
        }
    }
}
