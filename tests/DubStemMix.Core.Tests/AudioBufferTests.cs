using DubStemMix.Core.Audio;

namespace DubStemMix.Core.Tests;

public class AudioBufferTests
{
    [Fact]
    public void Options_are_256_512_and_1024_frames()
    {
        Assert.Equal([256, 512, 1024], AudioBufferOptions.All);
        Assert.Equal(512, AudioBufferOptions.DefaultFrames);
    }

    [Fact]
    public void Normalize_keeps_valid_sizes_and_falls_back_to_the_nearest()
    {
        Assert.Equal(256, AudioBufferOptions.Normalize(256));
        Assert.Equal(512, AudioBufferOptions.Normalize(512));
        Assert.Equal(1024, AudioBufferOptions.Normalize(1024));
        Assert.Equal(512, AudioBufferOptions.Normalize(0));
        Assert.Equal(512, AudioBufferOptions.Normalize(-4));
        Assert.Equal(256, AudioBufferOptions.Normalize(300));
        Assert.Equal(512, AudioBufferOptions.Normalize(700));
        Assert.Equal(1024, AudioBufferOptions.Normalize(9999));
    }

    [Fact]
    public void Latency_follows_the_sample_rate()
    {
        Assert.Equal(10.6667, AudioBufferOptions.Milliseconds(512, 48000), 3);
        Assert.Equal(11.6099, AudioBufferOptions.Milliseconds(512, 44100), 3);
        Assert.Equal(10, AudioBufferOptions.WasapiLatencyMilliseconds(256, 48000));
        Assert.Equal(11, AudioBufferOptions.WasapiLatencyMilliseconds(512, 48000));
        Assert.Equal(22, AudioBufferOptions.WasapiLatencyMilliseconds(1024, 48000));
        Assert.Equal(60, AudioBufferOptions.WinOutLatencyMilliseconds(256, 48000));
        Assert.Equal(60, AudioBufferOptions.WinOutLatencyMilliseconds(512, 48000));
        Assert.Equal(66, AudioBufferOptions.WinOutLatencyMilliseconds(1024, 48000));
        Assert.Equal(72, AudioBufferOptions.WinOutLatencyMilliseconds(1024, 44100));
    }

    [Fact]
    public void Latency_is_zero_for_an_invalid_sample_rate()
    {
        Assert.Equal(0, AudioBufferOptions.Milliseconds(512, 0));
    }

    [Fact]
    public void Song_probe_reads_the_duration_of_a_wav_file()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("song.wav"), 48000, 2, 0.5);

        Assert.Equal(0.5, SongProbe.DurationSeconds(path), 1);
        Assert.Equal(0, SongProbe.DurationSeconds(temp.File("missing.mp3")));
    }
}
