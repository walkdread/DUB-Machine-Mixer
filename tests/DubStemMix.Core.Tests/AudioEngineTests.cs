using DubStemMix.Core.Audio;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Tests;

public class AudioEngineTests
{
    [Fact]
    public void Engine_renders_loaded_stems_offline()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("full.wav"), 48000, 2, 0.5, 220, 0.2f);
        StemTrack track = StemLoader.Load(path, "FULL", 0, 48000);
        using var engine = new AudioEngine(48000);
        engine.SetTracks([track]);
        var state = new MixState();
        state.Strips[0].HasTrack = true;
        state.Strips[0].Fader = 0.8f;
        engine.SetSnapshot(state.ToSnapshot());

        engine.Play();
        var buffer = new float[960 * 2];
        float peak = 0;
        for (int block = 0; block < 20; block++)
        {
            int read = engine.Read(buffer, 0, buffer.Length);
            Assert.Equal(buffer.Length, read);
            for (int i = 0; i < read; i++)
            {
                Assert.True(float.IsFinite(buffer[i]));
                peak = MathF.Max(peak, MathF.Abs(buffer[i]));
            }
        }

        Assert.True(peak > 0.01f, "the engine rendered silence");
        Assert.True(engine.Position > 0.35);
        Assert.True(engine.MasterPeakL > 0);
    }

    [Fact]
    public void Muted_strips_do_not_reach_the_master()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("mute.wav"), 48000, 2, 0.25, 440, 0.5f);
        StemTrack track = StemLoader.Load(path, "MUTE", 1, 48000);
        using var engine = new AudioEngine(48000);
        engine.SetTracks([track]);
        var state = new MixState();
        state.Strips[1].HasTrack = true;
        state.Strips[1].Mute = true;
        engine.SetSnapshot(state.ToSnapshot());

        engine.Play();
        var buffer = new float[960 * 2];
        float peak = 0;
        for (int block = 0; block < 5; block++)
        {
            engine.Read(buffer, 0, buffer.Length);
            for (int i = 0; i < buffer.Length; i++)
            {
                peak = MathF.Max(peak, MathF.Abs(buffer[i]));
            }
        }

        Assert.True(peak < 1e-4f, $"a muted strip leaked: {peak}");
    }

    [Fact]
    public void Transport_loops_and_seeks()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("loop.wav"), 48000, 2, 0.1, 220, 0.2f);
        StemTrack track = StemLoader.Load(path, "LOOP", 0, 48000);
        using var engine = new AudioEngine(48000);
        engine.SetTracks([track]);
        var state = new MixState { Loop = true };
        state.Strips[0].HasTrack = true;
        engine.SetSnapshot(state.ToSnapshot());

        engine.Play();
        var buffer = new float[960 * 2];
        for (int block = 0; block < 10; block++)
        {
            engine.Read(buffer, 0, buffer.Length);
        }

        Assert.InRange(engine.Position, 0, engine.Duration);
        engine.Seek(0.05);
        Assert.Equal(0.05, engine.Position, 2);
        engine.Stop();
        Assert.Equal(0, engine.Position);
    }

    [Fact]
    public void Snapshot_controls_the_effect_buses()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("send.wav"), 48000, 2, 0.5, 220, 0.2f);
        StemTrack track = StemLoader.Load(path, "SEND", 0, 48000);
        using var engine = new AudioEngine(48000);
        engine.SetTracks([track]);
        var state = new MixState();
        state.Strips[0].HasTrack = true;
        state.SetSend(0, SendBus.delay, 0.8);
        state.SetSend(0, SendBus.reverb, 0.8);
        engine.SetSnapshot(state.ToSnapshot());

        engine.Play();
        var buffer = new float[960 * 2];
        float peak = 0;
        for (int block = 0; block < 50; block++)
        {
            engine.Read(buffer, 0, buffer.Length);
            for (int i = 0; i < buffer.Length; i++)
            {
                peak = MathF.Max(peak, MathF.Abs(buffer[i]));
            }
        }

        Assert.True(peak > 0.01f);
        Assert.True(engine.BusPeaks[0] > 0);
        Assert.True(engine.BusPeaks[1] > 0);
    }

    [Fact]
    public void Paused_engine_emits_silent_master_blocks_for_recording()
    {
        using var engine = new AudioEngine(48000);
        var blocks = new List<(float[] Left, float[] Right, int Frames)>();
        engine.MasterAudio += (left, right, frames) =>
            blocks.Add((left[..frames], right[..frames], frames));
        var buffer = new float[480 * 2];

        int read = engine.Read(buffer, 0, buffer.Length);

        Assert.Equal(buffer.Length, read);
        var block = Assert.Single(blocks);
        Assert.Equal(480, block.Frames);
        Assert.All(block.Left, sample => Assert.Equal(0f, sample));
        Assert.All(block.Right, sample => Assert.Equal(0f, sample));
        Assert.All(buffer, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void Clear_effects_does_not_throw_and_keeps_playing()
    {
        using var temp = new TempDirectory();
        string path = TestAudio.Sine(temp.File("panic.wav"), 48000, 2, 0.5, 220, 0.2f);
        StemTrack track = StemLoader.Load(path, "PANIC", 0, 48000);
        using var engine = new AudioEngine(48000);
        engine.SetTracks([track]);
        var state = new MixState();
        state.Strips[0].HasTrack = true;
        state.SetSend(0, SendBus.delay, 1);
        engine.SetSnapshot(state.ToSnapshot());
        engine.Play();

        var buffer = new float[480 * 2];
        engine.Read(buffer, 0, buffer.Length);
        engine.ClearEffects();
        engine.Read(buffer, 0, buffer.Length);

        Assert.True(engine.IsPlaying);
        for (int i = 0; i < buffer.Length; i++)
        {
            Assert.True(float.IsFinite(buffer[i]));
        }
    }
}
