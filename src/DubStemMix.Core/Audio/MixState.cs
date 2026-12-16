using System.Globalization;
using DubStemMix.Core.Models;
using DubStemMix.Core.Projects;

namespace DubStemMix.Core.Audio;

public enum ConsolePage
{
    Mix,
    Fx,
    Master,
}

public sealed class StripState
{
    public int Index { get; init; }
    public string Name { get; set; } = string.Empty;
    public float Fader { get; set; } = 0.8f;
    public float SendDelay { get; set; }
    public float SendReverb { get; set; }
    public float SendBus3 { get; set; }
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    public bool Throw { get; set; }
    public bool Keep { get; set; }
    public bool HasTrack { get; set; }
    public string FileName { get; set; } = string.Empty;

    public bool IsInstrument => Index is 4 or 5 && !HasTrack;
}

public sealed class BusState
{
    public SendBus Bus { get; init; }
    public string Model { get; set; } = "plate";
    public SendBus? SendTo { get; set; }
    public float SendAmount { get; set; }
    public float Return { get; set; }
}

public sealed class MixSnapshot
{
    public required StripSnapshot[] Strips { get; init; }
    public required BusSnapshot[] Buses { get; init; }
    public required float[] Fx { get; init; }
    public float MasterFader { get; init; } = 0.8f;
    public bool LimiterOn { get; init; } = true;
    public double Bpm { get; init; } = 120;
    public bool DelaySync { get; init; }
    public bool Loop { get; init; } = true;
    public bool SirenGate { get; init; }
    public bool SirenRise { get; init; }
    public bool SyndrumHit { get; init; }
    public bool SyndrumRoll { get; init; }
    public long Generation { get; init; }

    public float FxValue(FXParameter parameter) => Fx[(int)parameter];

    public static MixSnapshot Default { get; } = new()
    {
        Strips = Enumerable.Range(0, 8).Select(i => new StripSnapshot { Index = i, Fader = 0.8f }).ToArray(),
        Buses =
        [
            new BusSnapshot { Bus = SendBus.delay, Model = "delay", Return = 0.81f },
            new BusSnapshot { Bus = SendBus.reverb, Model = "plate", Return = 0.81f },
            new BusSnapshot { Bus = SendBus.bus3, Model = "phaser", Return = 1f },
        ],
        Fx = BuildDefaultFx(),
    };

    public static float[] BuildDefaultFx()
    {
        var values = new float[Enum.GetValues<FXParameter>().Length];
        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            values[(int)parameter] = (float)parameter.DefaultValue();
        }

        return values;
    }
}

public sealed class StripSnapshot
{
    public int Index { get; init; }
    public float Fader { get; init; } = 0.8f;
    public float SendDelay { get; init; }
    public float SendReverb { get; init; }
    public float SendBus3 { get; init; }
    public bool Mute { get; init; }
    public bool Solo { get; init; }
    public bool Throw { get; init; }
}

public sealed class BusSnapshot
{
    public SendBus Bus { get; init; }
    public string Model { get; init; } = "plate";
    public float Return { get; init; }
    public SendBus? SendTo { get; init; }
    public float SendAmount { get; init; }
}

/// <summary>The UI's mutable console state; the audio thread only ever sees an immutable snapshot.</summary>
public sealed class MixState
{
    public const int StripCount = 8;

    public StripState[] Strips { get; } = Enumerable.Range(0, StripCount)
        .Select(i => new StripState { Index = i, Name = $"STRIP {i + 1}" }).ToArray();

    public BusState[] Buses { get; } =
    [
        new() { Bus = SendBus.delay, Model = "delay" },
        new() { Bus = SendBus.reverb, Model = "plate" },
        new() { Bus = SendBus.bus3, Model = "phaser" },
    ];

    public double[] Fx { get; } = new double[Enum.GetValues<FXParameter>().Length];
    public float MasterFader { get; set; } = 0.8f;
    public bool LimiterOn { get; set; } = true;
    public double Bpm { get; set; } = 120;
    public bool DelaySync { get; set; }
    public bool Loop { get; set; } = true;
    public bool Dropping { get; set; }
    public ConsolePage Page { get; set; } = ConsolePage.Mix;
    public bool SirenGate { get; set; }
    public bool SirenRise { get; set; }
    public bool SyndrumRoll { get; set; }
    public long Generation { get; private set; }

    public event Action? Changed;

    public MixState()
    {
        ResetFactory();
    }

    public double GetFx(FXParameter parameter) => Fx[(int)parameter];

    public void SetFx(FXParameter parameter, double value, bool notify = true)
    {
        double normalized = Math.Clamp(value, 0, 1);
        Fx[(int)parameter] = normalized;
        switch (parameter)
        {
            case FXParameter.delayReturn:
                Buses[0].Return = (float)(normalized * normalized);
                break;
            case FXParameter.reverbReturn:
                Buses[1].Return = (float)(normalized * normalized);
                break;
            case FXParameter.phaserReturn:
                Buses[2].Return = (float)(normalized * normalized);
                break;
        }

        if (notify)
        {
            NotifyChanged();
        }
    }

    public void NotifyChanged()
    {
        Generation++;
        Changed?.Invoke();
    }

    public void SetFader(int strip, double value)
    {
        if (strip is < 0 or >= StripCount) return;

        // Strips 7 and 8 are the effect returns on the console; their faders hold the return
        // level on every page, exactly as the effect strips do on the original.
        if (strip == 6)
        {
            SetFx(FXParameter.delayReturn, value);
            return;
        }

        if (strip == 7)
        {
            SetFx(FXParameter.reverbReturn, value);
            return;
        }

        Strips[strip].Fader = (float)Math.Clamp(value, 0, 1);
        NotifyChanged();
    }

    public void SetMasterFader(double value)
    {
        MasterFader = (float)Math.Clamp(value, 0, 1);
        NotifyChanged();
    }

    public void SetSend(int strip, SendBus bus, double value)
    {
        if (strip is < 0 or >= StripCount) return;
        float v = (float)Math.Clamp(value, 0, 1);
        switch (bus)
        {
            case SendBus.delay: Strips[strip].SendDelay = v; break;
            case SendBus.reverb: Strips[strip].SendReverb = v; break;
            case SendBus.bus3: Strips[strip].SendBus3 = v; break;
        }

        NotifyChanged();
    }

    public void ToggleMute(int strip)
    {
        if (strip is < 0 or >= StripCount) return;
        Strips[strip].Mute = !Strips[strip].Mute;
        NotifyChanged();
    }

    public void ToggleSolo(int strip)
    {
        if (strip is < 0 or >= StripCount) return;
        Strips[strip].Solo = !Strips[strip].Solo;
        NotifyChanged();
    }

    public void ResetFactory()
    {
        for (int i = 0; i < Strips.Length; i++)
        {
            Strips[i].Mute = false;
            Strips[i].Solo = false;
            Strips[i].Throw = false;
            Strips[i].Keep = false;
            Strips[i].SendDelay = 0;
            Strips[i].SendReverb = 0;
            Strips[i].SendBus3 = 0;
        }

        Buses[0].Model = "delay";
        Buses[1].Model = "plate";
        Buses[2].Model = "phaser";
        foreach (BusState bus in Buses)
        {
            bus.SendTo = null;
            bus.SendAmount = 0;
        }

        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            Fx[(int)parameter] = parameter.DefaultValue();
        }

        Buses[0].Return = (float)Math.Pow(FXParameter.delayReturn.DefaultValue(), 2);
        Buses[1].Return = (float)Math.Pow(FXParameter.reverbReturn.DefaultValue(), 2);
        Buses[2].Return = (float)Math.Pow(FXParameter.phaserReturn.DefaultValue(), 2);
        MasterFader = 0.8f;
        LimiterOn = true;
        Bpm = 120;
        DelaySync = false;
        Loop = true;
        Dropping = false;
        SirenGate = false;
        SirenRise = false;
        SyndrumRoll = false;
        NotifyChanged();
    }

    public void ApplyProject(Project project)
    {
        project.ApplyFxDefaults();
        SetFx(FXParameter.delayTime, project.GetFx(FXParameter.delayTime), false);
        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            Fx[(int)parameter] = project.GetFx(parameter);
        }

        Buses[1].Model = project.EffectiveReverbModel;
        Buses[2].Model = project.EffectiveBus3Model;
        foreach (BusState bus in Buses)
        {
            if (project.BusSends is not null
                && project.BusSends.TryGetValue(bus.Bus.Key(), out string? target)
                && SendBusExtensions.FromKey(target) is { } destination)
            {
                bus.SendTo = destination;
            }
            else
            {
                bus.SendTo = null;
            }

            double send = project.GetFx(FXParameterExtensions.BusSendFrom(bus.Bus));
            bus.SendAmount = (float)(send * send);
            double returned = project.GetFx(bus.Bus switch
            {
                SendBus.delay => FXParameter.delayReturn,
                SendBus.reverb => FXParameter.reverbReturn,
                _ => FXParameter.phaserReturn,
            });
            bus.Return = (float)(returned * returned);
        }

        for (int i = 0; i < Strips.Length; i++)
        {
            string key = i.ToString(CultureInfo.InvariantCulture);
            if (project.StripNames is not null && project.StripNames.TryGetValue(key, out string? name))
            {
                Strips[i].Name = name;
            }

            Strips[i].Keep = project.Keep?.Contains(i) == true;
        }

        Bpm = project.Bpm ?? Bpm;
        DelaySync = project.DelaySync;
        Loop = project.Loop;
        NotifyChanged();
    }

    public MixSnapshot ToSnapshot()
    {
        var strips = new StripSnapshot[StripCount];
        for (int i = 0; i < StripCount; i++)
        {
            StripState strip = Strips[i];
            strips[i] = new StripSnapshot
            {
                Index = i,
                SendDelay = strip.SendDelay,
                SendReverb = strip.SendReverb,
                SendBus3 = strip.SendBus3,
                Mute = strip.Mute,
                Solo = strip.Solo,
                Throw = strip.Throw,
                Fader = Dropping && !strip.Keep ? 0f : strip.Fader,
            };
        }

        var buses = new BusSnapshot[Buses.Length];
        for (int i = 0; i < Buses.Length; i++)
        {
            BusState bus = Buses[i];
            double send = Fx[(int)FXParameterExtensions.BusSendFrom(bus.Bus)];
            double ret = Fx[(int)(bus.Bus switch
            {
                SendBus.delay => FXParameter.delayReturn,
                SendBus.reverb => FXParameter.reverbReturn,
                _ => FXParameter.phaserReturn,
            })];
            buses[i] = new BusSnapshot
            {
                Bus = bus.Bus,
                Model = bus.Model,
                Return = (float)(ret * ret),
                SendTo = bus.SendTo,
                SendAmount = (float)(send * send),
            };
        }

        float[] fx = new float[Fx.Length];
        for (int i = 0; i < Fx.Length; i++) fx[i] = (float)Fx[i];

        return new MixSnapshot
        {
            Strips = strips,
            Buses = buses,
            Fx = fx,
            MasterFader = MasterFader,
            LimiterOn = LimiterOn,
            Bpm = Bpm,
            DelaySync = DelaySync,
            Loop = Loop,
            SirenGate = SirenGate,
            SirenRise = SirenRise,
            SyndrumHit = false,
            SyndrumRoll = SyndrumRoll,
            Generation = Generation,
        };
    }
}
