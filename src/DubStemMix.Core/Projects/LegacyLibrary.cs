using System.Globalization;
using System.Text;
using DubStemMix.Core.Separation;

namespace DubStemMix.Core.Projects;

/// <summary>One stem file resolved inside a legacy library stem folder.</summary>
public sealed record LegacyStem(StemKind Kind, string Path);

/// <summary>
/// One song line of a DUB MACHINE MIX library (".dubset", "Dub Machine Mix Library 2").
/// The source is the original song; the stems folder may be empty until the song is prepared.
/// </summary>
public sealed class LegacyLibraryEntry
{
    public string SourcePath { get; set; } = string.Empty;
    public string StemsFolder { get; set; } = string.Empty;
    public int Flag { get; set; } = 1;
    public double Duration { get; set; }

    public string SourceFileName =>
        Path.GetFileName(SourcePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));

    private string BaseTitle
    {
        get
        {
            string name = SourceFileName;
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            return Path.GetFileNameWithoutExtension(name);
        }
    }

    public string Artist
    {
        get
        {
            SplitFileName(out string artist, out _);
            return artist;
        }
    }

    public string Title
    {
        get
        {
            SplitFileName(out _, out string title);
            return title;
        }
    }

    public string DisplayTitle => string.IsNullOrEmpty(Artist) ? Title : $"{Artist} — {Title}";

    public bool SourceExists => !string.IsNullOrWhiteSpace(SourcePath) && File.Exists(SourcePath);

    public bool HasStems => ResolveStems().Count == StemKinds.All.Count;

    /// <summary>The four stems in strip order, or an empty list when the folder is absent or incomplete.</summary>
    public IReadOnlyList<LegacyStem> ResolveStems()
    {
        if (string.IsNullOrWhiteSpace(StemsFolder) || !Directory.Exists(StemsFolder))
        {
            return [];
        }

        var stems = new List<LegacyStem>(StemKinds.All.Count);
        foreach (StemKind kind in StemKinds.All)
        {
            string path = Path.Combine(StemsFolder, kind.FileName());
            if (!File.Exists(path))
            {
                return [];
            }

            stems.Add(new LegacyStem(kind, path));
        }

        return stems;
    }

    private void SplitFileName(out string artist, out string title)
    {
        string baseName = BaseTitle;
        int separator = baseName.IndexOf(" - ", StringComparison.Ordinal);
        if (separator > 0 && separator + 3 < baseName.Length)
        {
            string left = baseName[..separator].Trim();
            string right = baseName[(separator + 3)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                artist = left;
                title = right;
                return;
            }
        }

        artist = string.Empty;
        title = baseName.Trim();
    }
}

/// <summary>
/// Reader and writer for the original "Dub Machine Mix Library 2" text format. It is a plain list of
/// quoted Windows paths with "\\" and "\"" escapes, parsed from both LF and CRLF files.
/// </summary>
public sealed class LegacyLibrary
{
    public const string FileExtension = "dubset";
    public const string Header = "Dub Machine Mix Library 2";

    public int Mode { get; set; }
    public List<LegacyLibraryEntry> Entries { get; set; } = [];

    public static LegacyLibrary Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    public static LegacyLibrary Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.StartsWith('\uFEFF'))
        {
            text = text[1..];
        }

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != Header)
        {
            throw new InvalidDataException(
                $"Not a Dub Machine Mix library: expected \"{Header}\" on line 1.");
        }

        if (!int.TryParse(lines[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode))
        {
            throw new InvalidDataException($"Line 2: the library mode must be an integer, got \"{lines[1].Trim()}\".");
        }

        if (!int.TryParse(lines[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
            || count < 0)
        {
            throw new InvalidDataException($"Line 3: the song count must be a non-negative integer, got \"{lines[2].Trim()}\".");
        }

        var library = new LegacyLibrary { Mode = mode };
        for (int lineIndex = 3; lineIndex < lines.Length && library.Entries.Count < count; lineIndex++)
        {
            string line = lines[lineIndex];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            library.Entries.Add(ParseEntry(line, lineIndex + 1));
        }

        if (library.Entries.Count < count)
        {
            throw new InvalidDataException(
                $"The library declares {count} songs but only {library.Entries.Count} were found.");
        }

        return library;
    }

    public string Serialize()
    {
        var builder = new StringBuilder();
        builder.Append(Header).Append('\n');
        builder.Append(Mode.ToString(CultureInfo.InvariantCulture)).Append('\n');
        builder.Append(Entries.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (LegacyLibraryEntry entry in Entries)
        {
            builder.Append('"').Append(Escape(entry.SourcePath)).Append('"');
            builder.Append(" \"").Append(Escape(entry.StemsFolder)).Append('"');
            builder.Append(' ').Append(entry.Flag.ToString(CultureInfo.InvariantCulture));
            builder.Append(' ').Append(entry.Duration.ToString("R", CultureInfo.InvariantCulture));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    public void Save(string path) =>
        File.WriteAllText(path, Serialize(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    /// <summary>The next entry after <paramref name="index"/> that already has four stems on disk.</summary>
    public LegacyLibraryEntry? NextPrepared(int index)
    {
        for (int i = Math.Max(0, index + 1); i < Entries.Count; i++)
        {
            if (Entries[i].HasStems)
            {
                return Entries[i];
            }
        }

        return null;
    }

    private static LegacyLibraryEntry ParseEntry(string line, int lineNumber)
    {
        int position = 0;
        try
        {
            string source = ReadQuoted(line, ref position);
            Expect(line, ref position, ' ');
            string stems = ReadQuoted(line, ref position);
            Expect(line, ref position, ' ');

            int flagStart = position;
            while (position < line.Length && !char.IsWhiteSpace(line[position]))
            {
                position++;
            }

            string flagText = line[flagStart..position];
            if (!int.TryParse(flagText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int flag))
            {
                throw new FormatException($"the entry flag must be an integer, got \"{flagText}\"");
            }

            Expect(line, ref position, ' ');
            int durationStart = position;
            while (position < line.Length && !char.IsWhiteSpace(line[position]))
            {
                position++;
            }

            string durationText = line[durationStart..position];
            if (!double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out double duration)
                || !double.IsFinite(duration))
            {
                throw new FormatException($"the duration must be a number, got \"{durationText}\"");
            }

            if (!string.IsNullOrWhiteSpace(line[position..]))
            {
                throw new FormatException("unexpected text after the duration");
            }

            return new LegacyLibraryEntry
            {
                SourcePath = source,
                StemsFolder = stems,
                Flag = flag,
                Duration = duration,
            };
        }
        catch (FormatException error)
        {
            throw new InvalidDataException($"Line {lineNumber}: {error.Message}", error);
        }
    }

    private static void Expect(string line, ref int position, char expected)
    {
        if (position >= line.Length || line[position] != expected)
        {
            throw new FormatException($"expected \"{expected}\" at column {position + 1}");
        }

        position++;
    }

    private static string ReadQuoted(string line, ref int position)
    {
        if (position >= line.Length || line[position] != '"')
        {
            throw new FormatException($"expected a quoted path at column {position + 1}");
        }

        position++;
        var value = new StringBuilder();
        while (position < line.Length)
        {
            char current = line[position++];
            if (current == '"')
            {
                return value.ToString();
            }

            if (current == '\\' && position < line.Length && (line[position] == '\\' || line[position] == '"'))
            {
                value.Append(line[position++]);
                continue;
            }

            value.Append(current);
        }

        throw new FormatException("the quoted path is not closed");
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (char character in value)
        {
            if (character == '\\' || character == '"')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
