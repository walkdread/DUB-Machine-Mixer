using DubStemMix.Core.Projects;
using DubStemMix.Core.Separation;

namespace DubStemMix.Core.Tests;

public class LegacyLibraryTests
{
    private const string Sample = """
        Dub Machine Mix Library 2
        0
        2
        "D:\\Music\\Alton Ellis - Baby I Love You.mp3" "D:\\Music\\Stems\\abc" 1 139.049813
        "D:\\Music\\Dub Inc - Grand périple.mp3" "" 1 226.979
        """;

    [Fact]
    public void Load_parses_header_mode_entries_and_unicode()
    {
        LegacyLibrary library = LegacyLibrary.Parse(Sample);

        Assert.Equal(0, library.Mode);
        Assert.Equal(2, library.Entries.Count);

        LegacyLibraryEntry first = library.Entries[0];
        Assert.Equal(@"D:\Music\Alton Ellis - Baby I Love You.mp3", first.SourcePath);
        Assert.Equal(@"D:\Music\Stems\abc", first.StemsFolder);
        Assert.Equal(1, first.Flag);
        Assert.Equal(139.049813, first.Duration, 6);
        Assert.Equal("Alton Ellis", first.Artist);
        Assert.Equal("Baby I Love You", first.Title);
        Assert.Equal("Alton Ellis — Baby I Love You", first.DisplayTitle);

        LegacyLibraryEntry second = library.Entries[1];
        Assert.Equal(@"D:\Music\Dub Inc - Grand périple.mp3", second.SourcePath);
        Assert.Equal(string.Empty, second.StemsFolder);
        Assert.Equal("Dub Inc", second.Artist);
        Assert.Equal("Grand périple", second.Title);
    }

    [Fact]
    public void Parse_accepts_crlf_bom_and_trailing_blank_lines()
    {
        string text = "\uFEFFDub Machine Mix Library 2\r\n0\r\n1\r\n" +
                      "\"D:\\\\Music\\\\Song.mp3\" \"\" 1 60.5\r\n\r\n";

        LegacyLibrary library = LegacyLibrary.Parse(text);

        Assert.Single(library.Entries);
        Assert.Equal(@"D:\Music\Song.mp3", library.Entries[0].SourcePath);
        Assert.Equal(60.5, library.Entries[0].Duration, 3);
    }

    [Fact]
    public void Parse_handles_escaped_quotes_and_keeps_unpaired_backslashes()
    {
        string text = """
            Dub Machine Mix Library 2
            0
            2
            "C:\\Music\\Artist \"Live\" - Song.mp3" "" 1 10
            "C:\Music\Song.mp3" "" 1 20
            """;

        LegacyLibrary library = LegacyLibrary.Parse(text);

        Assert.Equal("C:\\Music\\Artist \"Live\" - Song.mp3", library.Entries[0].SourcePath);
        Assert.Equal(@"C:\Music\Song.mp3", library.Entries[1].SourcePath);
    }

    [Fact]
    public void Load_rejects_an_unknown_header()
    {
        using var temp = new TempDirectory();
        string path = temp.File("other.dubset");
        File.WriteAllText(path, "Some Other Library\n0\n0\n");

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => LegacyLibrary.Load(path));
        Assert.Contains("Dub Machine Mix Library 2", error.Message);
    }

    [Fact]
    public void Parse_rejects_a_bad_mode_or_count()
    {
        Assert.Throws<InvalidDataException>(() => LegacyLibrary.Parse("Dub Machine Mix Library 2\nzero\n0\n"));
        Assert.Throws<InvalidDataException>(() => LegacyLibrary.Parse("Dub Machine Mix Library 2\n0\n-1\n"));
        Assert.Throws<InvalidDataException>(() => LegacyLibrary.Parse("Dub Machine Mix Library 2\n0\n"));
    }

    [Fact]
    public void Parse_reports_a_truncated_library()
    {
        string text = """
            Dub Machine Mix Library 2
            0
            3
            "D:\\a.mp3" "" 1 1
            """;

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => LegacyLibrary.Parse(text));
        Assert.Contains("3", error.Message);
        Assert.Contains("1", error.Message);
    }

    [Fact]
    public void Parse_reports_the_line_number_of_a_malformed_song()
    {
        string text = """
            Dub Machine Mix Library 2
            0
            1
            "D:\\a.mp3" "" x 1
            """;

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => LegacyLibrary.Parse(text));
        Assert.Contains("line 4", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_roundtrip_escapes_paths_and_preserves_values()
    {
        using var temp = new TempDirectory();
        string path = temp.File("Biblioteca.dubset");
        var library = new LegacyLibrary { Mode = 0 };
        library.Entries.Add(new LegacyLibraryEntry
        {
            SourcePath = @"D:\Música\Bold One & Clint Eastwood - Dry Up Your Tears [12¨ mix].mp3",
            StemsFolder = @"D:\Música\DubStemMix\Stems\a24545ee",
            Flag = 1,
            Duration = 342.04735416666665,
        });
        library.Entries.Add(new LegacyLibraryEntry
        {
            SourcePath = @"D:\Música\Say ""Dub"" - Song.mp3",
            StemsFolder = string.Empty,
            Flag = 1,
            Duration = 12.5,
        });

        library.Save(path);
        string raw = File.ReadAllText(path);
        LegacyLibrary loaded = LegacyLibrary.Load(path);

        Assert.StartsWith("Dub Machine Mix Library 2", raw);
        Assert.Contains(@"D:\\Música\\Bold One", raw);
        Assert.Contains("Say \\\"Dub\\\" - Song.mp3", raw);
        Assert.Equal(2, loaded.Entries.Count);
        Assert.Equal(library.Entries[0].SourcePath, loaded.Entries[0].SourcePath);
        Assert.Equal(library.Entries[0].StemsFolder, loaded.Entries[0].StemsFolder);
        Assert.Equal(342.04735416666665, loaded.Entries[0].Duration, 10);
        Assert.Equal(library.Entries[1].SourcePath, loaded.Entries[1].SourcePath);
        Assert.Equal(string.Empty, loaded.Entries[1].StemsFolder);
    }

    [Fact]
    public void Title_comes_from_the_file_name_when_there_is_no_artist_separator()
    {
        var entry = new LegacyLibraryEntry { SourcePath = @"D:\Music\untitled.mp3" };

        Assert.Equal(string.Empty, entry.Artist);
        Assert.Equal("untitled", entry.Title);
        Assert.Equal("untitled", entry.DisplayTitle);
    }

    [Fact]
    public void Title_and_artist_split_on_the_first_separator()
    {
        var entry = new LegacyLibraryEntry { SourcePath = @"D:\Music\A - B - C.flac" };

        Assert.Equal("A", entry.Artist);
        Assert.Equal("B - C", entry.Title);
    }

    [Fact]
    public void Resolve_stems_needs_all_four_wavs_in_the_stems_folder()
    {
        using var temp = new TempDirectory();
        string stems = temp.File("stems");
        Directory.CreateDirectory(stems);
        foreach (StemKind kind in StemKinds.All)
        {
            File.WriteAllBytes(Path.Combine(stems, kind.FileName()), [1]);
        }

        var entry = new LegacyLibraryEntry { StemsFolder = stems };
        IReadOnlyList<LegacyStem> resolved = entry.ResolveStems();

        Assert.True(entry.HasStems);
        Assert.Equal(4, resolved.Count);
        Assert.Equal(StemKind.Drums, resolved[0].Kind);
        Assert.Equal(0, resolved[0].Kind.StripIndex());
        Assert.Equal(Path.Combine(stems, "drums.wav"), resolved[0].Path);
        Assert.Equal(Path.Combine(stems, "vocals.wav"), resolved[3].Path);

        File.Delete(Path.Combine(stems, "vocals.wav"));
        Assert.False(entry.HasStems);
        Assert.Empty(entry.ResolveStems());
    }

    [Fact]
    public void Missing_or_empty_stems_folder_means_no_stems()
    {
        Assert.False(new LegacyLibraryEntry { StemsFolder = string.Empty }.HasStems);
        Assert.False(new LegacyLibraryEntry { StemsFolder = @"Z:\does\not\exist" }.HasStems);
    }

    [Fact]
    public void Source_exists_checks_the_file_on_disk()
    {
        using var temp = new TempDirectory();
        string source = temp.File("song.mp3");
        var entry = new LegacyLibraryEntry { SourcePath = source };

        Assert.False(entry.SourceExists);
        File.WriteAllBytes(source, [1, 2, 3]);
        Assert.True(entry.SourceExists);
    }

    [Fact]
    public void Next_prepared_skips_unprepared_songs_and_stops_at_the_end()
    {
        using var temp = new TempDirectory();
        string fistStems = CreateStemFolder(temp.File("stems-one"));
        string secondStems = CreateStemFolder(temp.File("stems-two"));
        var library = new LegacyLibrary { Mode = 0 };
        library.Entries.Add(new LegacyLibraryEntry { SourcePath = temp.File("one.mp3"), StemsFolder = fistStems });
        library.Entries.Add(new LegacyLibraryEntry { SourcePath = temp.File("two.mp3"), StemsFolder = string.Empty });
        library.Entries.Add(new LegacyLibraryEntry { SourcePath = temp.File("three.mp3"), StemsFolder = secondStems });

        Assert.Same(library.Entries[2], library.NextPrepared(0));
        Assert.Same(library.Entries[2], library.NextPrepared(1));
        Assert.Null(library.NextPrepared(2));
        Assert.Same(library.Entries[0], library.NextPrepared(-1));
    }

    private static string CreateStemFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (StemKind kind in StemKinds.All)
        {
            File.WriteAllBytes(Path.Combine(folder, kind.FileName()), [1]);
        }

        return folder;
    }
}
