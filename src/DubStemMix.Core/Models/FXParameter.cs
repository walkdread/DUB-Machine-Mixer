using System.Globalization;

namespace DubStemMix.Core.Models;

/// <summary>
/// Parameters driven by the FX page. Values cross the console and UI boundary normalized to 0…1;
/// conversion to real units (and display) happens here. Names are persisted in projects: never rename a case.
/// </summary>
public enum FXParameter
{
    delayTime,
    delayFeedback,
    delayWow,
    delayLowCut,
    delayHighCut,
    delayToReverb,
    reverbDecay,
    reverbDamping,
    reverbPredelay,
    reverbLowCut,
    reverbTone,
    phaserRate,
    phaserDepth,
    phaserFeedback,
    phaserCenter,
    phaserStereo,
    delayReturn,
    reverbReturn,
    phaserReturn,

    // Master chain.
    masterHighPass,
    killBass,
    killMid,
    killTop,
    dubplate,
    crackle,

    // Delay additions.
    delayHeads,
    delayPingPong,

    // Bus-to-bus sends.
    reverbSend,
    bus3Send,

    // Instruments of strips 5 and 6.
    sirenPitch,
    sirenRate,
    sirenWave,
    sirenDelay,
    sirenReverb,
    sirenBus3,
    syndrumPitch,
    syndrumDecay,
    syndrumRoll,
    syndrumDelay,
    syndrumReverb,
    syndrumBus3,
}

public static class FXParameterExtensions
{
    /// <summary>FX page (BANK RIGHT): knobs of strips 1 to 8, top to bottom.</summary>
    public static readonly FXParameter?[][] Layout =
    [
        [FXParameter.delayTime, FXParameter.delayFeedback, FXParameter.delayWow],
        [FXParameter.delayLowCut, FXParameter.delayHighCut, null],
        [FXParameter.reverbDecay, FXParameter.reverbDamping, FXParameter.reverbPredelay],
        [FXParameter.reverbLowCut, FXParameter.reverbTone, null],
        [FXParameter.phaserRate, FXParameter.phaserDepth, FXParameter.phaserFeedback],
        [FXParameter.phaserCenter, FXParameter.phaserStereo, null],
        [FXParameter.delayReturn, FXParameter.reverbReturn, FXParameter.phaserReturn],
        [FXParameter.delayToReverb, FXParameter.reverbSend, FXParameter.bus3Send],
    ];

    /// <summary>Effect strips 7 and 8 on the MIX page, top to bottom.</summary>
    public static readonly FXParameter[][] EffectStripLayout =
    [
        [FXParameter.delayTime, FXParameter.delayFeedback, FXParameter.reverbDecay],
        [FXParameter.phaserRate, FXParameter.delayToReverb, FXParameter.reverbSend],
    ];

    public static readonly FXParameter[] EffectStripFaders =
    [
        FXParameter.delayReturn,
        FXParameter.reverbReturn,
    ];

    /// <summary>Knobs of the instrument strips 5 and 6 on the MIX page.</summary>
    public static readonly FXParameter[][] InstrumentLayout =
    [
        [FXParameter.sirenPitch, FXParameter.sirenRate, FXParameter.sirenDelay],
        [FXParameter.syndrumPitch, FXParameter.syndrumDecay, FXParameter.syndrumDelay],
    ];

    public static readonly FXParameter[][] InstrumentSends =
    [
        [FXParameter.sirenDelay, FXParameter.sirenReverb, FXParameter.sirenBus3],
        [FXParameter.syndrumDelay, FXParameter.syndrumReverb, FXParameter.syndrumBus3],
    ];

    /// <summary>MASTER page.</summary>
    public static readonly FXParameter?[][] MasterLayout =
    [
        [FXParameter.masterHighPass, null, null],
        [FXParameter.killBass, FXParameter.killMid, FXParameter.killTop],
        [FXParameter.dubplate, FXParameter.crackle, null],
        [FXParameter.delayHeads, FXParameter.delayPingPong, null],
        [null, null, null],
        [null, null, null],
        [null, null, null],
        [null, null, null],
    ];

    public static readonly string[] HeadPatterns = ["1", "2", "3", "1+2", "2+3", "1+3", "1+2+3"];

    public static readonly (string Label, double Beats)[] RollDivisions =
    [
        ("1/8", 0.5),
        ("1/8T", 1.0 / 3.0),
        ("1/16", 0.25),
    ];

    /// <summary>Steps of the big knob, in Hz; the first one is "off".</summary>
    public static readonly double[] HighPassSteps =
        [20, 70, 100, 150, 200, 300, 500, 800, 1000, 2000, 5000, 10_000];

    /// <summary>Normalized value choosing a step of a stepped parameter (the middle of its range).</summary>
    public static double Step(int index, int count) => (index + 0.5) / count;

    /// <summary>The send bus this parameter belongs to; null for the master chain.</summary>
    public static SendBus? Bus(this FXParameter parameter) => parameter switch
    {
        FXParameter.delayTime or FXParameter.delayFeedback or FXParameter.delayWow
            or FXParameter.delayLowCut or FXParameter.delayHighCut or FXParameter.delayToReverb
            or FXParameter.delayReturn or FXParameter.delayHeads or FXParameter.delayPingPong => SendBus.delay,
        FXParameter.reverbDecay or FXParameter.reverbDamping or FXParameter.reverbPredelay
            or FXParameter.reverbLowCut or FXParameter.reverbTone or FXParameter.reverbReturn
            or FXParameter.reverbSend => SendBus.reverb,
        FXParameter.phaserRate or FXParameter.phaserDepth or FXParameter.phaserFeedback
            or FXParameter.phaserCenter or FXParameter.phaserStereo or FXParameter.phaserReturn
            or FXParameter.bus3Send => SendBus.bus3,
        FXParameter.sirenDelay or FXParameter.syndrumDelay => SendBus.delay,
        FXParameter.sirenReverb or FXParameter.syndrumReverb => SendBus.reverb,
        FXParameter.sirenBus3 or FXParameter.syndrumBus3 => SendBus.bus3,
        _ => null,
    };

    public static bool IsBusSend(this FXParameter parameter) =>
        parameter is FXParameter.delayToReverb or FXParameter.reverbSend or FXParameter.bus3Send;

    public static FXParameter BusSendFrom(SendBus source) => source switch
    {
        SendBus.delay => FXParameter.delayToReverb,
        SendBus.reverb => FXParameter.reverbSend,
        SendBus.bus3 => FXParameter.bus3Send,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    public static string Label(this FXParameter parameter) => parameter switch
    {
        FXParameter.delayTime => "TIME",
        FXParameter.delayFeedback => "FEEDBACK",
        FXParameter.phaserFeedback => "RESONANCE",
        FXParameter.delayWow => "WOW",
        FXParameter.delayLowCut or FXParameter.reverbLowCut => "LOW CUT",
        FXParameter.delayHighCut => "HIGH CUT",
        FXParameter.delayToReverb => "DLY→REV",
        FXParameter.reverbDecay => "DECAY",
        FXParameter.reverbDamping => "DAMPING",
        FXParameter.reverbPredelay => "PREDELAY",
        FXParameter.reverbTone => "TONE",
        FXParameter.phaserRate => "RATE",
        FXParameter.phaserDepth => "DEPTH",
        FXParameter.phaserCenter => "CENTER",
        FXParameter.phaserStereo => "STEREO",
        FXParameter.delayReturn => "DLY RETURN",
        FXParameter.reverbReturn => "REV RETURN",
        FXParameter.phaserReturn => "PHS RETURN",
        FXParameter.masterHighPass => "BIG KNOB",
        FXParameter.killBass => "BASS",
        FXParameter.killMid => "MID",
        FXParameter.killTop => "TOP",
        FXParameter.dubplate => "DUBPLATE",
        FXParameter.crackle => "CRACKLE",
        FXParameter.delayHeads => "HEADS",
        FXParameter.delayPingPong => "PING-PONG",
        FXParameter.reverbSend => "REV→",
        FXParameter.bus3Send => "B3→",
        FXParameter.sirenPitch or FXParameter.syndrumPitch => "PITCH",
        FXParameter.sirenRate => "RATE",
        FXParameter.sirenWave => "WAVE",
        FXParameter.syndrumDecay => "DECAY",
        FXParameter.syndrumRoll => "ROLL",
        FXParameter.sirenDelay or FXParameter.syndrumDelay => "DLY",
        FXParameter.sirenReverb or FXParameter.syndrumReverb => "REV",
        FXParameter.sirenBus3 or FXParameter.syndrumBus3 => "B3",
        _ => parameter.ToString().ToUpperInvariant(),
    };

    public static string MasterGroup(this FXParameter parameter) => parameter switch
    {
        FXParameter.masterHighPass => "BIG KNOB",
        FXParameter.killBass or FXParameter.killMid or FXParameter.killTop => "KILLS",
        FXParameter.dubplate or FXParameter.crackle => "DUBPLATE",
        FXParameter.delayHeads or FXParameter.delayPingPong => "DELAY+",
        _ => string.Empty,
    };

    public static double DefaultValue(this FXParameter parameter) => parameter switch
    {
        FXParameter.delayTime => 0.62,
        FXParameter.delayFeedback => 0.5,
        FXParameter.delayWow => 0.25,
        FXParameter.delayLowCut => 0.45,
        FXParameter.delayHighCut => 0.55,
        FXParameter.reverbDecay => 0.7,
        FXParameter.reverbDamping => 0.4,
        FXParameter.reverbPredelay => 0.1,
        FXParameter.reverbLowCut => 0.55,
        FXParameter.reverbTone => 0.65,
        FXParameter.phaserRate => 0.35,
        FXParameter.phaserDepth => 0.75,
        FXParameter.phaserFeedback => 0.74,
        FXParameter.phaserCenter => 0.5,
        FXParameter.phaserStereo => 0.5,
        FXParameter.delayReturn or FXParameter.reverbReturn => 0.9,
        FXParameter.phaserReturn => 1,
        FXParameter.masterHighPass or FXParameter.dubplate or FXParameter.crackle
            or FXParameter.delayHeads or FXParameter.delayPingPong => 0,
        FXParameter.delayToReverb or FXParameter.reverbSend or FXParameter.bus3Send => 0,
        FXParameter.killBass or FXParameter.killMid or FXParameter.killTop => 1,
        FXParameter.sirenPitch or FXParameter.syndrumPitch or FXParameter.syndrumDecay
            or FXParameter.sirenDelay or FXParameter.syndrumDelay => 0.5,
        FXParameter.sirenRate => 0.45,
        FXParameter.sirenWave or FXParameter.sirenReverb or FXParameter.sirenBus3
            or FXParameter.syndrumReverb or FXParameter.syndrumBus3 => 0,
        FXParameter.syndrumRoll => Step(2, RollDivisions.Length),
        _ => 0,
    };

    /// <summary>Real units: seconds, Hz, coefficient or linear gain.</summary>
    public static float Value(this FXParameter parameter, double normalized)
    {
        double n = Math.Clamp(normalized, 0, 1);

        double Exp(double low, double high) => low * Math.Pow(high / low, n);

        double value = parameter switch
        {
            FXParameter.delayTime => Exp(0.04, 1.5),
            FXParameter.delayFeedback => n * 1.15,
            FXParameter.delayLowCut => Exp(20, 1500),
            FXParameter.delayHighCut => Exp(400, 14_000),
            FXParameter.reverbDecay => 0.2 + 0.77 * n,
            FXParameter.reverbDamping => 0.9 * n,
            FXParameter.reverbPredelay => 0.2 * n,
            FXParameter.reverbLowCut => Exp(20, 800),
            FXParameter.reverbTone => Exp(800, 16_000),
            FXParameter.phaserRate => Exp(0.05, 8),
            FXParameter.phaserFeedback => 0.95 * n,
            FXParameter.phaserCenter => Exp(200, 2000),
            FXParameter.delayWow or FXParameter.phaserDepth or FXParameter.phaserStereo => n,
            FXParameter.delayToReverb or FXParameter.reverbSend or FXParameter.bus3Send
                or FXParameter.delayReturn or FXParameter.reverbReturn or FXParameter.phaserReturn => n * n,
            FXParameter.masterHighPass => HighPassSteps[Math.Min(HighPassSteps.Length - 1, (int)(n * HighPassSteps.Length))],
            FXParameter.killBass or FXParameter.killMid or FXParameter.killTop => n * n,
            FXParameter.dubplate or FXParameter.crackle or FXParameter.delayPingPong => n,
            FXParameter.delayHeads => Math.Min(HeadPatterns.Length - 1, (int)(n * HeadPatterns.Length)),
            FXParameter.sirenPitch => Exp(150, 1500),
            FXParameter.sirenRate => Exp(0.3, 12),
            FXParameter.sirenWave => n >= 0.5 ? 1 : 0,
            FXParameter.syndrumPitch => Exp(80, 1200),
            FXParameter.syndrumDecay => Exp(0.08, 1.5),
            FXParameter.syndrumRoll => Math.Min(RollDivisions.Length - 1, (int)(n * RollDivisions.Length)),
            FXParameter.sirenDelay or FXParameter.sirenReverb or FXParameter.sirenBus3
                or FXParameter.syndrumDelay or FXParameter.syndrumReverb or FXParameter.syndrumBus3 => n * n,
            _ => 0,
        };

        return (float)value;
    }

    public static string Display(this FXParameter parameter, double normalized)
    {
        double value = parameter.Value(normalized);
        string Invariant(FormattableString text) => FormattableString.Invariant(text);

        return parameter switch
        {
            FXParameter.delayTime or FXParameter.reverbPredelay => Invariant($"{Math.Round(value * 1000)} ms"),
            FXParameter.delayLowCut or FXParameter.delayHighCut or FXParameter.reverbLowCut
                or FXParameter.reverbTone or FXParameter.phaserCenter => value >= 1000
                    ? Invariant($"{value / 1000:0.0} kHz")
                    : Invariant($"{Math.Round(value)} Hz"),
            FXParameter.phaserRate => Invariant($"{value:0.00} Hz"),
            FXParameter.delayFeedback => Invariant($"{Math.Round(value * 100)} %"),
            FXParameter.delayToReverb or FXParameter.reverbSend or FXParameter.bus3Send
                or FXParameter.delayReturn or FXParameter.reverbReturn or FXParameter.phaserReturn
                or FXParameter.killBass or FXParameter.killMid or FXParameter.killTop => value < 0.001
                    ? "−∞ dB"
                    : Invariant($"{20 * Math.Log10(value):+0;-0;0} dB").Replace("-", "−"),
            FXParameter.masterHighPass => value <= 20
                ? "OFF"
                : value >= 1000 ? Invariant($"{value / 1000:0} kHz") : Invariant($"{Math.Round(value)} Hz"),
            FXParameter.delayHeads => HeadPatterns[(int)value],
            FXParameter.sirenPitch or FXParameter.syndrumPitch => Invariant($"{Math.Round(value)} Hz"),
            FXParameter.sirenRate => Invariant($"{value:0.00} Hz"),
            FXParameter.syndrumDecay => Invariant($"{Math.Round(value * 1000)} ms"),
            FXParameter.sirenWave => value < 0.5 ? "SQUARE" : "TRIANGLE",
            FXParameter.syndrumRoll => RollDivisions[(int)value].Label,
            _ => Invariant($"{Math.Round(Math.Clamp(normalized, 0, 1) * 100)} %"),
        };
    }

    /// <summary>Label of a bus-send knob for its current target, with the buses' short names.</summary>
    public static string SendLabel(this FXParameter parameter, SendBus? target, Func<SendBus, string>? names = null)
    {
        names ??= bus => bus.ShortName();
        if (!parameter.IsBusSend() || parameter.Bus() is not { } source)
        {
            return parameter.Label();
        }

        return $"{names(source)}→{(target is { } t ? names(t) : "—")}";
    }
}
