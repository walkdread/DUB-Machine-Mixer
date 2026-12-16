using DubStemMix.Core.Audio;

namespace DubStemMix.Core.Tests;

public class StemTrackTests
{
    [Fact]
    public void Stereo_wav_is_decoded_at_engine_rate()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("kick.wav"), 48000, 2, 0.1, 220, 0.25f);

        StemTrack track = StemLoader.Load(path, "KICK", 0, 48000);

        Assert.Equal(4800, track.Frames);
        Assert.Equal(48000, track.SampleRate);
        Assert.Equal(0.1, track.Duration, 3);
        Assert.Equal(0, track.Strip);
        track.ReadFrame(0, out float left, out float right);
        Assert.Equal(0, left, 5);
        Assert.True(MathF.Abs(right) > 0);
        Assert.True(track.MemoryBytes > 0);
    }

    [Fact]
    public void Mono_wav_is_spread_to_stereo()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("vocal.wav"), 44100, 1, 0.2, 330, 0.1f);

        StemTrack track = StemLoader.Load(path, "VOCAL", 3, 48000);

        Assert.Equal(48000, track.SampleRate);
        Assert.InRange(track.Frames, 9500, 9700);
        track.ReadFrame(1, out float left, out float right);
        Assert.Equal(left, right, 6);
    }

    [Fact]
    public void Missing_file_is_reported()
    {
        using var temp = new TempDirectory();
        Assert.Throws<FileNotFoundException>(() =>
            StemLoader.Load(temp.File("nope.wav"), "NOPE", 0, 48000));
    }

    [Fact]
    public void Out_of_range_frames_read_as_silence()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("short.wav"), 48000, 2, 0.05);
        StemTrack track = StemLoader.Load(path, "SHORT", 1, 48000);

        track.ReadFrame(-1, out float a, out float b);
        Assert.Equal(0, a);
        Assert.Equal(0, b);
        track.ReadFrame(track.Frames, out a, out b);
        Assert.Equal(0, a);
        Assert.Equal(0, b);
    }

    [Theory]
    [InlineData("Kick_Drum-loop.wav", "KICK DRUM LOOP")]
    [InlineData("bass.wav", "BASS")]
    [InlineData("guitar--dub.wav", "GUITAR DUB")]
    public void Name_from_file_is_readable(string file, string expected)
    {
        Assert.Equal(expected, StemLoader.NameFromFile(file));
    }
}
