using DubStemMix.Core.Audio;
using DubStemMix.Core.Midi;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Control;

/// <summary>Global gestures played by the effect strips while their button is held.</summary>
public enum EffectGesture
{
    Hold,
    Double,
    FxOnly,
    TapeStop,
}

public enum InstrumentGesture
{
    Siren,
    Rise,
    Hit,
    Roll,
}

/// <summary>
/// Turns console events into mix actions: pages, soft takeover, effect and instrument gestures,
/// bank navigation and PANIC. It knows nothing about MIDI or WPF, which keeps it testable.
/// </summary>
public sealed class SurfaceController
{
    public const int SurfaceStripCount = 8;
    public const int EffectStripStart = 6;
    public const int FirstInstrumentStrip = 4;
    public const double PickupWindow = 0.04;
    private static readonly TimeSpan PanicWindow = TimeSpan.FromSeconds(1.5);

    private struct Physical
    {
        public double? Value;
        public bool Picked;
    }

    private readonly Physical[,] _knobs = new Physical[SurfaceStripCount, 3];
    private readonly Physical[] _faders = new Physical[SurfaceStripCount];
    private Physical _master = new() { Picked = true };
    private readonly HashSet<EffectGesture> _gestures = [];
    private readonly HashSet<InstrumentGesture> _instrumentGestures = [];
    private DateTime? _bankLeftDown;
    private DateTime? _bankRightDown;
    private ConsolePage? _pageBeforeBank;

    public SurfaceController(MixState state)
    {
        State = state;

        // The effect strips and the instruments start on saved values: their controls must catch up.
        for (int strip = EffectStripStart; strip < SurfaceStripCount; strip++)
        {
            _faders[strip].Picked = false;
            for (int row = 0; row < 3; row++)
            {
                _knobs[strip, row].Picked = false;
            }
        }

        for (int strip = FirstInstrumentStrip; strip < EffectStripStart; strip++)
        {
            for (int row = 0; row < 3; row++)
            {
                _knobs[strip, row].Picked = false;
            }
        }
    }

    public MixState State { get; }
    public ConsolePage Page => State.Page;
    public bool Dropping { get; private set; }
    public bool Holding => _gestures.Contains(EffectGesture.Hold);
    public bool Doubling => _gestures.Contains(EffectGesture.Double);
    public bool FxOnly => _gestures.Contains(EffectGesture.FxOnly);
    public bool TapeStopping => _gestures.Contains(EffectGesture.TapeStop);
    public bool SirenGate => _instrumentGestures.Contains(InstrumentGesture.Siren);
    public bool SirenRise => _instrumentGestures.Contains(InstrumentGesture.Rise);
    public bool SyndrumRoll => _instrumentGestures.Contains(InstrumentGesture.Roll);
    public bool IsInstrumentGesture => _instrumentGestures.Count > 0;
    public IReadOnlySet<EffectGesture> Gestures => _gestures;
    public IReadOnlySet<InstrumentGesture> InstrumentGestures => _instrumentGestures;

    /// <summary>A controller action changed the mix; the audio engine needs a fresh snapshot.</summary>
    public event Action? Changed;

    public event Action? PageChanged;
    public event Action? PanicRequested;
    public event Action? InstrumentsChanged;
    public event Action? LedsChanged;

    public bool BankLeftLed => Page != ConsolePage.Fx;
    public bool BankRightLed => Page != ConsolePage.Mix;

    public void Handle(SurfaceEvent surfaceEvent)
    {
        switch (surfaceEvent.Kind)
        {
            case SurfaceEventKind.Knob:
                HandleKnob(surfaceEvent.Strip, surfaceEvent.Row, surfaceEvent.Value);
                break;
            case SurfaceEventKind.Fader:
                HandleFader(surfaceEvent.Strip, surfaceEvent.Value);
                break;
            case SurfaceEventKind.Master:
                HandleMaster(surfaceEvent.Value);
                break;
            case SurfaceEventKind.Button:
                HandleButton(surfaceEvent.Button, surfaceEvent.Strip, surfaceEvent.Pressed);
                break;
        }
    }

    public void SetPage(ConsolePage page)
    {
        if (State.Page == page)
        {
            return;
        }

        State.Page = page;
        for (int strip = 0; strip < SurfaceStripCount; strip++)
        {
            for (int row = 0; row < 3; row++)
            {
                double? target = KnobTarget(strip, row);
                _knobs[strip, row].Picked = target is { } value
                                            && _knobs[strip, row].Value is { } physical
                                            && Math.Abs(physical - value) <= PickupWindow;
            }
        }

        PageChanged?.Invoke();
        LedsChanged?.Invoke();
    }

    public void NextPage() => SetPage(Page switch
    {
        ConsolePage.Mix => ConsolePage.Fx,
        ConsolePage.Fx => ConsolePage.Master,
        _ => ConsolePage.Mix,
    });

    public void SetDropping(bool dropping)
    {
        if (Dropping == dropping)
        {
            return;
        }

        Dropping = dropping;
        State.Dropping = dropping;
        State.NotifyChanged();
        Changed?.Invoke();
    }

    public void Panic()
    {
        _gestures.Clear();
        _instrumentGestures.Clear();
        InstrumentsChanged?.Invoke();
        PanicRequested?.Invoke();
        LedsChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Called after a screen control moved, so the physical control catches up instead of jumping.</summary>
    public void ReleaseKnob(int strip, int row)
    {
        if (strip is < 0 or >= SurfaceStripCount || row is < 0 or > 2)
        {
            return;
        }

        _knobs[strip, row] = new Physical { Picked = false };
    }

    public void ReleaseFader(int strip)
    {
        if (strip is < 0 or >= SurfaceStripCount)
        {
            return;
        }

        _faders[strip] = new Physical { Picked = false };
    }

    public void ReleaseMaster() => _master = new Physical { Picked = false };

    public FXParameter? KnobParameter(int strip, int row)
    {
        if (strip is < 0 or >= SurfaceStripCount || row is < 0 or > 2)
        {
            return null;
        }

        if (Page == ConsolePage.Mix)
        {
            return MixKnob(strip, row);
        }

        return Page switch
        {
            ConsolePage.Fx => FXParameterExtensions.Layout[strip][row],
            ConsolePage.Master => FXParameterExtensions.MasterLayout[strip][row],
            _ => null,
        };
    }

    public bool IsInstrument(int strip) =>
        strip is >= FirstInstrumentStrip and < EffectStripStart && !State.Strips[strip].HasTrack;

    public string? FaderName(int strip) => strip switch
    {
        EffectStripStart => "DLY RETURN",
        EffectStripStart + 1 => "REV RETURN",
        _ => null,
    };

    private void HandleKnob(int strip, int row, double value)
    {
        if (strip is < 0 or >= SurfaceStripCount || row is < 0 or > 2)
        {
            return;
        }

        double clamped = Math.Clamp(value, 0, 1);
        FXParameter? parameter = KnobParameter(strip, row);
        if (parameter is { } fxParameter)
        {
            if (PickUp(ref _knobs[strip, row], clamped, State.GetFx(fxParameter),
                    adoptUnknown: false))
            {
                State.SetFx(fxParameter, clamped);
                Changed?.Invoke();
            }

            return;
        }

        SendBus bus = row switch
        {
            0 => SendBus.delay,
            1 => SendBus.reverb,
            _ => SendBus.bus3,
        };
        double current = bus switch
        {
            SendBus.delay => State.Strips[strip].SendDelay,
            SendBus.reverb => State.Strips[strip].SendReverb,
            _ => State.Strips[strip].SendBus3,
        };

        if (PickUp(ref _knobs[strip, row], clamped, current, adoptUnknown: true))
        {
            State.SetSend(strip, bus, clamped);
            Changed?.Invoke();
        }
    }

    private void HandleFader(int strip, double value)
    {
        if (strip is < 0 or >= SurfaceStripCount)
        {
            return;
        }

        double clamped = Math.Clamp(value, 0, 1);
        if (strip >= EffectStripStart)
        {
            FXParameter parameter = strip == EffectStripStart
                ? FXParameter.delayReturn
                : FXParameter.reverbReturn;
            if (PickUp(ref _faders[strip], clamped, State.GetFx(parameter), adoptUnknown: false))
            {
                State.SetFx(parameter, clamped);
                Changed?.Invoke();
            }

            return;
        }

        if (PickUp(ref _faders[strip], clamped, State.Strips[strip].Fader, adoptUnknown: true))
        {
            State.SetFader(strip, clamped);
            Changed?.Invoke();
        }
    }

    private void HandleMaster(double value)
    {
        double clamped = Math.Clamp(value, 0, 1);
        if (PickUp(ref _master, clamped, State.MasterFader, adoptUnknown: true))
        {
            State.SetMasterFader(clamped);
            Changed?.Invoke();
        }
    }

    private void HandleButton(SurfaceButton button, int strip, bool pressed)
    {
        switch (button)
        {
            case SurfaceButton.BankLeft:
                HandleBank(left: true, pressed);
                return;
            case SurfaceButton.BankRight:
                HandleBank(left: false, pressed);
                return;
            case SurfaceButton.SoloMode:
                return;
        }

        if (strip is < 0 or >= SurfaceStripCount)
        {
            return;
        }

        if (strip >= EffectStripStart)
        {
            EffectGesture? gesture = (strip, button) switch
            {
                (EffectStripStart, SurfaceButton.Mute) => EffectGesture.Hold,
                (EffectStripStart, SurfaceButton.RecArm) => EffectGesture.Double,
                (EffectStripStart + 1, SurfaceButton.Mute) => EffectGesture.FxOnly,
                (EffectStripStart + 1, SurfaceButton.RecArm) => EffectGesture.TapeStop,
                _ => null,
            };
            if (gesture is { } effectGesture)
            {
                SetEffectGesture(effectGesture, pressed);
                return;
            }

            HandleRegularButton(button, strip, pressed);
            return;
        }

        if (IsInstrument(strip))
        {
            InstrumentGesture? gesture = (strip, button) switch
            {
                (FirstInstrumentStrip, SurfaceButton.Mute) => InstrumentGesture.Siren,
                (FirstInstrumentStrip, SurfaceButton.RecArm) => InstrumentGesture.Rise,
                (FirstInstrumentStrip + 1, SurfaceButton.Mute) => InstrumentGesture.Hit,
                (FirstInstrumentStrip + 1, SurfaceButton.RecArm) => InstrumentGesture.Roll,
                _ => null,
            };
            if (gesture is { } instrumentGesture)
            {
                SetInstrumentGesture(instrumentGesture, pressed);
                return;
            }
        }

        HandleRegularButton(button, strip, pressed);
    }

    private void HandleRegularButton(SurfaceButton button, int strip, bool pressed)
    {
        if (!pressed)
        {
            return;
        }

        switch (button)
        {
            case SurfaceButton.Mute:
                State.ToggleMute(strip);
                break;
            case SurfaceButton.Solo:
                State.ToggleSolo(strip);
                break;
            case SurfaceButton.RecArm:
                State.Strips[strip].Throw = !State.Strips[strip].Throw;
                State.NotifyChanged();
                break;
            default:
                return;
        }

        LedsChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SetEffectGesture(EffectGesture gesture, bool on)
    {
        if (_gestures.Contains(gesture) == on)
        {
            return;
        }

        if (on)
        {
            _gestures.Add(gesture);
        }
        else
        {
            _gestures.Remove(gesture);
        }

        LedsChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SetInstrumentGesture(InstrumentGesture gesture, bool on)
    {
        if (_instrumentGestures.Contains(gesture) == on)
        {
            return;
        }

        if (on)
        {
            _instrumentGestures.Add(gesture);
        }
        else
        {
            _instrumentGestures.Remove(gesture);
        }

        InstrumentsChanged?.Invoke();
        LedsChanged?.Invoke();
        Changed?.Invoke();
    }

    private void HandleBank(bool left, bool pressed)
    {
        DateTime now = DateTime.UtcNow;
        if (left)
        {
            _bankLeftDown = pressed ? now : null;
        }
        else
        {
            _bankRightDown = pressed ? now : null;
        }

        if (!pressed)
        {
            if (_bankLeftDown is null && _bankRightDown is null)
            {
                _pageBeforeBank = null;
            }

            return;
        }

        DateTime? other = left ? _bankRightDown : _bankLeftDown;
        if (other is { } otherDown && now - otherDown < PanicWindow)
        {
            if (_pageBeforeBank is { } previous)
            {
                SetPage(previous);
            }

            _bankLeftDown = null;
            _bankRightDown = null;
            _pageBeforeBank = null;
            Panic();
            return;
        }

        _pageBeforeBank = Page;
        SetPage(left ? ConsolePage.Mix : Page switch
        {
            ConsolePage.Mix => ConsolePage.Fx,
            ConsolePage.Fx => ConsolePage.Master,
            _ => ConsolePage.Mix,
        });
    }

    private bool PickUp(ref Physical control, double physical, double current, bool adoptUnknown)
    {
        if (control.Picked)
        {
            control.Value = physical;
            return true;
        }

        bool near = Math.Abs(physical - current) <= PickupWindow;
        bool crossed = control.Value is { } previous
            ? (previous - current) * (physical - current) <= 0
            : adoptUnknown;
        control.Picked = near || crossed;
        control.Value = physical;
        return control.Picked;
    }

    private FXParameter? MixKnob(int strip, int row)
    {
        if (strip >= EffectStripStart)
        {
            return FXParameterExtensions.EffectStripLayout[strip - EffectStripStart][row];
        }

        if (IsInstrument(strip))
        {
            return FXParameterExtensions.InstrumentLayout[strip - FirstInstrumentStrip][row];
        }

        return null;
    }

    private double? KnobTarget(int strip, int row)
    {
        FXParameter? parameter = KnobParameter(strip, row);
        if (parameter is { } value)
        {
            return State.GetFx(value);
        }

        if (Page != ConsolePage.Mix)
        {
            return null;
        }

        return row switch
        {
            0 => State.Strips[strip].SendDelay,
            1 => State.Strips[strip].SendReverb,
            _ => State.Strips[strip].SendBus3,
        };
    }

    public bool GetLed(SurfaceButton button, int strip)
    {
        if (strip is < 0 or >= SurfaceStripCount)
        {
            return false;
        }

        if (strip >= EffectStripStart)
        {
            bool second = strip == EffectStripStart + 1;
            return button switch
            {
                SurfaceButton.Mute => _gestures.Contains(second ? EffectGesture.FxOnly : EffectGesture.Hold),
                SurfaceButton.RecArm => _gestures.Contains(second ? EffectGesture.TapeStop : EffectGesture.Double),
                _ => false,
            };
        }

        if (IsInstrument(strip))
        {
            bool syndrum = strip == FirstInstrumentStrip + 1;
            return button switch
            {
                SurfaceButton.Mute => _instrumentGestures.Contains(syndrum ? InstrumentGesture.Hit : InstrumentGesture.Siren),
                SurfaceButton.RecArm => _instrumentGestures.Contains(syndrum ? InstrumentGesture.Roll : InstrumentGesture.Rise),
                SurfaceButton.Solo => false,
                _ => false,
            };
        }

        return button switch
        {
            SurfaceButton.Mute => State.Strips[strip].Mute,
            SurfaceButton.Solo => State.Strips[strip].Solo,
            SurfaceButton.RecArm => State.Strips[strip].Throw,
            _ => false,
        };
    }
}
