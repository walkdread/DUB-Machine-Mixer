using System.Text.Json;
using DubStemMix.Core.Models;
using DubStemMix.Core.Projects;

namespace DubStemMix.Core.Tests;

public class ProjectTests
{
    [Fact]
    public void New_project_has_every_fx_default()
    {
        Project project = Project.NewProject();

        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            Assert.True(project.Fx.ContainsKey(parameter.ToString()));
            Assert.Equal(parameter.DefaultValue(), project.GetFx(parameter), 6);
        }
    }

    [Fact]
    public void Roundtrip_preserves_values_and_unknown_keys()
    {
        using var temp = new TempDirectory();
        string path = temp.File("song.dubstem");
        var project = Project.NewProject();
        project.Title = "Midnight Version";
        project.Duration = 252.5;
        project.Bpm = 72;
        project.DelaySync = true;
        project.Loop = false;
        project.SetFx(FXParameter.delayTime, 0.25);
        project.StripNames = new Dictionary<string, string> { ["0"] = "DRUMS", ["3"] = "KEYS" };
        project.Keep = [0, 2];
        project.BusSends = new Dictionary<string, string> { ["delay"] = "reverb" };
        project.ReverbModel = "spring";
        project.Extra = new Dictionary<string, JsonElement>
        {
            ["futureFeature"] = JsonSerializer.SerializeToElement(new { enabled = true }),
        };

        project.Save(path);
        Project loaded = Project.Load(path);

        Assert.Equal("Midnight Version", loaded.Title);
        Assert.Equal(252.5, loaded.Duration, 3);
        Assert.Equal(72, loaded.Bpm);
        Assert.True(loaded.DelaySync);
        Assert.False(loaded.Loop);
        Assert.Equal(0.25, loaded.GetFx(FXParameter.delayTime), 6);
        Assert.Equal("DRUMS", loaded.StripName(0, "x"));
        Assert.Equal("KEYS", loaded.StripName(3, "x"));
        Assert.Equal("x", loaded.StripName(1, "x"));
        Assert.Equal([0, 2], loaded.Keep);
        Assert.Equal("spring", loaded.EffectiveReverbModel);
        Assert.Equal("reverb", loaded.BusSends!["delay"]);
        Assert.True(loaded.Extra!.ContainsKey("futureFeature"));
    }

    [Fact]
    public void Loading_fills_missing_fx_values()
    {
        using var temp = new TempDirectory();
        string path = temp.File("old.dubstem");
        File.WriteAllText(path, """
            {
              "version": 1,
              "title": "Old",
              "fx": { "delayTime": 0.1 }
            }
            """);

        Project loaded = Project.Load(path);

        Assert.Equal(0.1, loaded.GetFx(FXParameter.delayTime), 6);
        Assert.Equal(FXParameter.reverbDecay.DefaultValue(), loaded.GetFx(FXParameter.reverbDecay), 6);
    }

    [Fact]
    public void File_reference_falls_back_to_the_relative_path()
    {
        using var temp = new TempDirectory();
        string document = temp.File("song.dubstem");
        string stem = temp.File("stems/kick.wav");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(stem)!);
        File.WriteAllBytes(stem, [1, 2, 3]);

        var reference = new FileReference(stem, document);
        Assert.Equal("stems/kick.wav", reference.RelativePath);
        Assert.Equal(System.IO.Path.GetFullPath(stem), reference.Resolve(document));
    }

    [Fact]
    public void File_reference_survives_a_moved_project()
    {
        using var temp = new TempDirectory();
        string originalDocument = temp.File("old/song.dubstem");
        string stem = temp.File("old/stems/kick.wav");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(stem)!);
        File.WriteAllBytes(stem, [1]);

        var reference = new FileReference(stem, originalDocument);
        string movedFolder = temp.File("new");
        Directory.CreateDirectory(movedFolder);
        string movedStem = System.IO.Path.Combine(movedFolder, "stems", "kick.wav");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(movedStem)!);
        File.Copy(stem, movedStem);

        Assert.Equal(System.IO.Path.GetFullPath(movedStem),
            reference.Resolve(System.IO.Path.Combine(movedFolder, "song.dubstem")));
    }

    [Fact]
    public void Setlist_add_and_resolve()
    {
        using var temp = new TempDirectory();
        string setlistPath = temp.File("show.dubset");
        string projectPath = temp.File("song.dubstem");
        var setlist = new Setlist { Name = "Sunday" };
        File.WriteAllText(projectPath, "{}");

        Assert.True(setlist.Add(projectPath));
        Assert.False(setlist.Add(projectPath));
        setlist.Save(setlistPath);

        Setlist loaded = Setlist.Load(setlistPath);
        Assert.Single(loaded.Projects);
        Assert.Equal("Sunday", loaded.Name);
        Assert.Equal(System.IO.Path.GetFullPath(projectPath), loaded.Projects[0].Resolve(setlistPath));
    }

    [Fact]
    public void Separated_assigns_each_stem_to_a_strip()
    {
        using var temp = new TempDirectory();
        var stems = new List<(string Url, string Name)>
        {
            (temp.File("drums.wav"), "DRUMS"),
            (temp.File("bass.wav"), "BASS"),
        };

        Project project = Project.Separated("Song", stems, temp.File("mix.wav"), 128, 120,
            temp.File("song.dubstem"));

        Assert.Equal(2, project.Stems.Count);
        Assert.Equal(0, project.Stems[0].Strip);
        Assert.Equal(1, project.Stems[1].Strip);
        Assert.Equal("DRUMS", project.StripName(0, "x"));
        Assert.Single(project.Pool);
    }
}
