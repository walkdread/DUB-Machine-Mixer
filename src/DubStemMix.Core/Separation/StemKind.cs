namespace DubStemMix.Core.Separation;

/// <summary>The four htdemucs outputs, in the order the model returns them and the order of strips 1-4.</summary>
public enum StemKind
{
    Drums,
    Bass,
    Other,
    Vocals,
}

public static class StemKinds
{
    public static IReadOnlyList<StemKind> All { get; } =
        [StemKind.Drums, StemKind.Bass, StemKind.Other, StemKind.Vocals];

    public static int Row(this StemKind kind) => (int)kind;

    public static int StripIndex(this StemKind kind) => (int)kind;

    public static string Label(this StemKind kind) => kind switch
    {
        StemKind.Drums => "DRUMS",
        StemKind.Bass => "BASS",
        StemKind.Other => "OTHER",
        _ => "VOCALS",
    };

    public static string FileName(this StemKind kind) => kind switch
    {
        StemKind.Drums => "drums.wav",
        StemKind.Bass => "bass.wav",
        StemKind.Other => "other.wav",
        _ => "vocals.wav",
    };

    public static bool TryParse(string? value, out StemKind kind)
    {
        if (Enum.TryParse(value, ignoreCase: true, out kind)
            && Enum.IsDefined(kind))
        {
            return true;
        }

        kind = default;
        return false;
    }
}
