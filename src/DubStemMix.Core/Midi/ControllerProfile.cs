namespace DubStemMix.Core.Midi;

public enum SurfaceEventKind
{
    Knob,
    Fader,
    Master,
    Button,
}

public enum SurfaceButton
{
    Mute,
    Solo,
    RecArm,
    BankLeft,
    BankRight,
    SoloMode,
}

/// <summary>An abstract console event: the mix logic never sees MIDI.</summary>
public readonly record struct SurfaceEvent(
    SurfaceEventKind Kind,
    int Strip = 0,
    int Row = 0,
    double Value = 0,
    SurfaceButton Button = SurfaceButton.Mute,
    bool Pressed = false)
{
    public static SurfaceEvent Knob(int strip, int row, double value) =>
        new(SurfaceEventKind.Knob, strip, row, value);

    public static SurfaceEvent Fader(int strip, double value) =>
        new(SurfaceEventKind.Fader, strip, Value: value);

    public static SurfaceEvent Master(double value) =>
        new(SurfaceEventKind.Master, Value: value);

    public static SurfaceEvent ButtonPressed(SurfaceButton button, int strip, bool pressed) =>
        new(SurfaceEventKind.Button, strip, Button: button, Pressed: pressed);
}

/// <summary>
/// A controller's factory mapping as data: what each MIDI message means and which notes light the LEDs.
/// Adding a controller with the MIDImix geometry is a matter of writing one of these.
/// </summary>
public sealed class ControllerProfile
{
    public string Name { get; init; } = "Akai MIDImix";
    public string DeviceNameContains { get; init; } = "MIDI Mix";
    public required int[][] KnobCC { get; init; }
    public required int[] FaderCC { get; init; }
    public required int MasterCC { get; init; }
    public required int[] MuteNotes { get; init; }
    public required int[] SoloNotes { get; init; }
    public required int[] RecArmNotes { get; init; }
    public required int BankLeftNote { get; init; }
    public required int BankRightNote { get; init; }
    public int? SoloModeNote { get; init; }
    public bool HasLeds { get; init; } = true;

    /// <summary>Akai MIDImix, factory mapping, channel 1, verified on the console.</summary>
    public static ControllerProfile MidiMix { get; } = new()
    {
        Name = "Akai MIDImix",
        DeviceNameContains = "MIDI Mix",
        KnobCC =
        [
            [16, 17, 18], [20, 21, 22], [24, 25, 26], [28, 29, 30],
            [46, 47, 48], [50, 51, 52], [54, 55, 56], [58, 59, 60],
        ],
        FaderCC = [19, 23, 27, 31, 49, 53, 57, 61],
        MasterCC = 62,
        MuteNotes = [1, 4, 7, 10, 13, 16, 19, 22],
        SoloNotes = [2, 5, 8, 11, 14, 17, 20, 23],
        RecArmNotes = [3, 6, 9, 12, 15, 18, 21, 24],
        BankLeftNote = 25,
        BankRightNote = 26,
        SoloModeNote = 27,
        HasLeds = true,
    };

    public static ControllerProfile[] All { get; } = [MidiMix];

    /// <summary>A 3-byte channel message → a surface event, or null when the profile does not know it.</summary>
    public SurfaceEvent? Decode(int status, int data1, int data2)
    {
        switch (status & 0xF0)
        {
            case 0xB0:
                {
                    double value = Math.Clamp(data2, 0, 127) / 127.0;
                    if (data1 == MasterCC)
                    {
                        return SurfaceEvent.Master(value);
                    }

                    int fader = Array.IndexOf(FaderCC, data1);
                    if (fader >= 0)
                    {
                        return SurfaceEvent.Fader(fader, value);
                    }

                    for (int strip = 0; strip < KnobCC.Length; strip++)
                    {
                        int row = Array.IndexOf(KnobCC[strip], data1);
                        if (row >= 0)
                        {
                            return SurfaceEvent.Knob(strip, row, value);
                        }
                    }

                    return null;
                }
            case 0x90:
            case 0x80:
                {
                    bool pressed = (status & 0xF0) == 0x90 && data2 > 0;
                    if (data1 == BankLeftNote)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.BankLeft, 0, pressed);
                    }

                    if (data1 == BankRightNote)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, pressed);
                    }

                    if (SoloModeNote is { } soloMode && data1 == soloMode)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.SoloMode, 0, pressed);
                    }

                    int mute = Array.IndexOf(MuteNotes, data1);
                    if (mute >= 0)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.Mute, mute, pressed);
                    }

                    int solo = Array.IndexOf(SoloNotes, data1);
                    if (solo >= 0)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.Solo, solo, pressed);
                    }

                    int rec = Array.IndexOf(RecArmNotes, data1);
                    if (rec >= 0)
                    {
                        return SurfaceEvent.ButtonPressed(SurfaceButton.RecArm, rec, pressed);
                    }

                    return null;
                }
            default:
                return null;
        }
    }

    /// <summary>Describes a control change or note that <see cref="Decode"/> rejected.</summary>
    public static string? UnmappedDescription(int status, int data1)
    {
        int channel = (status & 0x0F) + 1;
        return (status & 0xF0) switch
        {
            0xB0 => $"CC {data1} on channel {channel}",
            0x90 or 0x80 => $"note {data1} on channel {channel}",
            _ => null,
        };
    }
}
