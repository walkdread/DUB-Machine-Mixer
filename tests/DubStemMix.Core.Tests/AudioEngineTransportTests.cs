using DubStemMix.Core.Audio;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Tests;

/// <summary>
/// Regression tests for transport changes (pause, stop, seek, loop, end of song, panic). A transport
/// change must never leave a step in the output: a step is heard as a click or a burst of static.
/// </summary>
public class AudioEngineTransportTests
{
    private const int Rate = 48000;
    private const int BlockFrames = 480; // 10 ms at 48 kHz
    private const float ClickLimit = 0.06f; // natural slew of the 0.5 sine used here is ~0.017

    [Fact]
    public void Pause_fades_to_silence_and_resumes_without_a_step()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "pause.wav", seconds: 1.0);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        var tracker = new StepTracker();

        engine.Play();
        for (int i = 0; i < 10; i++)
        {
            ReadBlock(engine, buffer);
        }

        Assert.False(stepIsSilent(buffer));
        tracker.Feed(buffer);
        engine.Pause();
        Assert.False(engine.IsPlaying);

        for (int i = 0; i < 30; i++)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"pause produced a step of {tracker.MaxStep:0.0000}");
        Assert.True(tracker.Peak > 0.3f, $"the track was not audible before pausing: {tracker.Peak:0.000}");
        Assert.Equal(0f, tracker.LastLeft);
        Assert.Equal(0f, tracker.LastRight);

        double pausedAt = engine.Position;
        Assert.InRange(pausedAt, 0.100, 0.120);
        ReadBlock(engine, buffer);
        Assert.Equal(pausedAt, engine.Position);

        // Resuming must fade back in from zero and continue from the paused position.
        tracker = new StepTracker();
        tracker.Feed(new float[2]);
        engine.Play();
        for (int i = 0; i < 30; i++)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"resume produced a step of {tracker.MaxStep:0.0000}");
        Assert.True(tracker.Peak > 0.3f, $"the track did not come back after resume: {tracker.Peak:0.000}");
        Assert.True(engine.Position > pausedAt + 0.25, "playback did not continue from the paused position");
    }

    [Fact]
    public void Stop_fades_without_a_click_and_next_play_starts_clean()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "stop.wav", seconds: 1.0);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        MixState state = Mix(fader: 1f, master: 1f, loop: true);
        state.SetSend(0, SendBus.delay, 1);
        state.SetSend(0, SendBus.reverb, 1);
        state.SetFx(FXParameter.delayTime, 0.05);
        state.SetFx(FXParameter.delayFeedback, 0.7);
        state.SetFx(FXParameter.delayReturn, 1);
        state.SetFx(FXParameter.reverbReturn, 1);
        engine.SetSnapshot(state.ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        var tracker = new StepTracker();

        engine.Play();
        int blocks = 0;
        do
        {
            ReadBlock(engine, buffer);
            blocks++;
        }
        while (blocks < 40 && EndFramePeak(buffer) < 0.15f);

        tracker.Feed(buffer);
        engine.Stop();
        Assert.False(engine.IsPlaying);
        Assert.Equal(0, engine.Position);

        for (int i = 0; i < 20; i++)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"stop produced a step of {tracker.MaxStep:0.0000}");
        Assert.True(tracker.Peak > 0.2f, "the track was not audible before stopping");
        Assert.Equal(0f, tracker.LastLeft);
        Assert.Equal(0f, tracker.LastRight);
        Assert.Equal(0, engine.Position);

        // Starting again must begin from the top with empty effects and no step.
        var restart = new StepTracker();
        restart.Feed(new float[2]);
        engine.Play();
        for (int i = 0; i < 10; i++)
        {
            ReadBlock(engine, buffer);
            restart.Feed(buffer);
        }

        Assert.True(restart.MaxStep < ClickLimit, $"restart produced a step of {restart.MaxStep:0.0000}");
        Assert.True(restart.Peak > 0.3f, "restart produced no audio");
        Assert.InRange(engine.Position, 0.080, 0.120);
    }

    [Fact]
    public void Seek_during_playback_crossfades_instead_of_clicking()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "seek.wav", seconds: 1.0, frequency: 233);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        var tracker = new StepTracker();

        engine.Play();
        for (int i = 0; i < 5; i++)
        {
            ReadBlock(engine, buffer);
        }

        tracker.Feed(buffer);
        engine.Seek(0.4);
        for (int i = 0; i < 20; i++)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"seek produced a step of {tracker.MaxStep:0.0000}");
        Assert.True(tracker.Peak > 0.3f);
        Assert.Equal(0.4 + 20 * BlockFrames / (double)Rate, engine.Position, 2);
    }

    [Fact]
    public void Seek_requested_from_the_audio_callback_wins_over_the_rendered_block()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "seek-race.wav", seconds: 1.0, frequency: 233);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];

        engine.Play();
        ReadBlock(engine, buffer);
        ReadBlock(engine, buffer);
        bool sought = false;
        engine.MasterAudio += (_, _, _) =>
        {
            if (!sought)
            {
                sought = true;
                engine.Seek(0.5);
            }
        };

        ReadBlock(engine, buffer);

        Assert.True(sought);
        Assert.Equal(0.5, engine.Position, 3);

        ReadBlock(engine, buffer);
        Assert.Equal(0.5 + BlockFrames / (double)Rate, engine.Position, 3);
    }

    [Fact]
    public void Stop_requested_from_the_audio_callback_is_not_overwritten_by_the_block()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "stop-race.wav", seconds: 1.0);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];

        engine.Play();
        ReadBlock(engine, buffer);
        bool stopped = false;
        engine.MasterAudio += (_, _, _) =>
        {
            if (!stopped)
            {
                stopped = true;
                engine.Stop();
            }
        };

        ReadBlock(engine, buffer);

        Assert.True(stopped);
        Assert.False(engine.IsPlaying);
        Assert.Equal(0, engine.Position);

        ReadBlock(engine, buffer);
        ReadBlock(engine, buffer);
        Assert.Equal(0, engine.Position);
        Assert.All(buffer, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void Loop_wraps_without_a_gap_or_click()
    {
        using var temp = new TempDirectory();
        // 0.05 s = 2400 frames = 12 whole cycles of 240 Hz: the seam is continuous on disk.
        string path = TestAudio.Sine(temp.File("loop.wav"), Rate, 2, 0.05, 240, 0.5f);
        StemTrack track = StemLoader.Load(path, "LOOP", 0, Rate);
        Assert.Equal(2400, track.Frames);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        var tracker = new StepTracker();
        tracker.Feed(new float[2]);

        engine.Play();
        for (int block = 0; block < 15; block++) // 7200 frames = three full loops
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
            if (block > 0)
            {
                Assert.True(BlockPeak(buffer) > 0.3f, $"loop gap in block {block}");
            }
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"loop seam produced a step of {tracker.MaxStep:0.0000}");
        Assert.InRange(engine.Position, 0, engine.Duration);
    }

    [Fact]
    public void Track_end_fades_out_instead_of_cutting()
    {
        using var temp = new TempDirectory();
        const int frames = 12345; // ends far from a zero crossing
        string path = TestAudio.WriteWav(temp.File("end.wav"), Rate, 2, frames / (double)Rate, (frame, channel) =>
            0.5f * MathF.Sin((float)(2 * Math.PI * 220 * frame / Rate) + (channel == 1 ? 0.3f : 0)));
        StemTrack track = StemLoader.Load(path, "END", 0, Rate);
        Assert.Equal(frames, track.Frames);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: false).ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        var tracker = new StepTracker();
        int ended = 0;
        engine.PlaybackEnded += () => ended++;
        engine.Play();

        int blocks = 0;
        while (engine.IsPlaying && blocks < 60)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
            blocks++;
        }

        Assert.False(engine.IsPlaying);
        Assert.Equal(1, ended);
        Assert.True(tracker.MaxStep < ClickLimit, $"track end produced a step of {tracker.MaxStep:0.0000}");
        Assert.Equal(engine.Duration, engine.Position, 3);

        // The next Play rewinds and fades in cleanly.
        var restart = new StepTracker();
        restart.Feed(new float[2]);
        engine.Play();
        Assert.Equal(0, engine.Position);
        ReadBlock(engine, buffer);
        restart.Feed(buffer);
        Assert.True(restart.MaxStep < ClickLimit, $"replay start produced a step of {restart.MaxStep:0.0000}");
        Assert.True(restart.Peak > 0.01f);
        Assert.InRange(engine.Position, 0.009, 0.011);
    }

    [Fact]
    public void Master_meters_decay_while_transport_is_silent()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "meters.wav", seconds: 1.0);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        engine.SetSnapshot(Mix(fader: 1f, master: 1f, loop: true).ToSnapshot());
        var buffer = new float[BlockFrames * 2];

        engine.Play();
        for (int i = 0; i < 5; i++)
        {
            ReadBlock(engine, buffer);
        }

        Assert.True(engine.MasterPeakL > 0.1f);
        Assert.True(engine.MasterPeakR > 0.1f);
        engine.Pause();
        for (int i = 0; i < 30; i++)
        {
            ReadBlock(engine, buffer);
        }

        Assert.True(engine.MasterPeakL < 0.001f, $"master L meter froze at {engine.MasterPeakL:0.0000}");
        Assert.True(engine.MasterPeakR < 0.001f, $"master R meter froze at {engine.MasterPeakR:0.0000}");
    }

    [Fact]
    public void Panic_fades_the_effect_tails_instead_of_cutting_them()
    {
        using var temp = new TempDirectory();
        StemTrack track = LoadSine(temp, "panic.wav", seconds: 1.0);
        using var engine = new AudioEngine(Rate);
        engine.SetTracks([track]);
        MixState state = Mix(fader: 1f, master: 1f, loop: true);
        state.SetSend(0, SendBus.delay, 1);
        state.SetSend(0, SendBus.reverb, 1);
        state.SetFx(FXParameter.delayTime, 0.05);
        state.SetFx(FXParameter.delayFeedback, 0.7);
        state.SetFx(FXParameter.delayReturn, 1);
        state.SetFx(FXParameter.reverbDecay, 0.8);
        state.SetFx(FXParameter.reverbReturn, 1);
        engine.SetSnapshot(state.ToSnapshot());
        var buffer = new float[BlockFrames * 2];

        engine.Play();
        var tracker = new StepTracker();
        int blocks = 0;
        do
        {
            ReadBlock(engine, buffer);
            blocks++;
        }
        while (blocks < 100 && EndFramePeak(buffer) < 0.15f);

        tracker.Feed(buffer);
        engine.ClearEffects();
        for (int i = 0; i < 20; i++)
        {
            ReadBlock(engine, buffer);
            tracker.Feed(buffer);
        }

        Assert.True(tracker.MaxStep < ClickLimit, $"panic produced a step of {tracker.MaxStep:0.0000}");
        Assert.True(engine.IsPlaying);

        // Once the 60 ms fade is over and the input is muted, no tail may come back.
        state.Strips[0].Mute = true;
        engine.SetSnapshot(state.ToSnapshot());
        engine.ClearEffects();
        for (int i = 0; i < 20; i++)
        {
            ReadBlock(engine, buffer);
        }

        Assert.True(BlockPeak(buffer) < 1e-5f, $"a tail survived the panic: {BlockPeak(buffer):0.0000}");
    }

    [Fact]
    public void Gain_reduction_readout_resets_between_meter_ticks()
    {
        using var temp = new TempDirectory();
        var tracks = new List<StemTrack>();
        for (int i = 0; i < 3; i++)
        {
            string path = TestAudio.Sine(temp.File($"loud-{i}.wav"), Rate, 2, 1.0, 220, 0.5f);
            tracks.Add(StemLoader.Load(path, $"LOUD {i}", i, Rate));
        }

        using var engine = new AudioEngine(Rate);
        engine.SetTracks(tracks);
        var state = new MixState { Loop = true, MasterFader = 1f };
        for (int i = 0; i < 3; i++)
        {
            state.Strips[i].HasTrack = true;
            state.Strips[i].Fader = 1f;
        }

        engine.SetSnapshot(state.ToSnapshot());
        var buffer = new float[BlockFrames * 2];
        engine.Play();
        for (int i = 0; i < 10; i++)
        {
            ReadBlock(engine, buffer);
        }

        Assert.True(engine.GainReductionDb > 0.5f, $"the limiter did not work: {engine.GainReductionDb:0.00} dB");
        engine.Pause();
        for (int i = 0; i < 20; i++)
        {
            ReadBlock(engine, buffer);
        }

        engine.ResetGainReduction();
        ReadBlock(engine, buffer);
        Assert.Equal(0f, engine.GainReductionDb);
    }

    private static StemTrack LoadSine(TempDirectory temp, string name, double seconds = 1.0,
        double frequency = 220, float amplitude = 0.5f)
    {
        string path = TestAudio.Sine(temp.File(name), Rate, 2, seconds, frequency, amplitude);
        return StemLoader.Load(path, name, 0, Rate);
    }

    private static MixState Mix(float fader, float master, bool loop)
    {
        var state = new MixState { Loop = loop, MasterFader = master };
        state.Strips[0].HasTrack = true;
        state.Strips[0].Fader = fader;
        return state;
    }

    private static void ReadBlock(AudioEngine engine, float[] buffer)
    {
        int read = engine.Read(buffer, 0, buffer.Length);
        Assert.Equal(buffer.Length, read);
    }

    private static bool stepIsSilent(float[] buffer) => BlockPeak(buffer) < 1e-4f;

    private static float BlockPeak(float[] buffer)
    {
        float peak = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            peak = MathF.Max(peak, MathF.Abs(buffer[i]));
        }

        return peak;
    }

    private static float EndFramePeak(float[] buffer) =>
        MathF.Max(MathF.Abs(buffer[^2]), MathF.Abs(buffer[^1]));

    private sealed class StepTracker
    {
        private bool _hasPrevious;
        private float _previousLeft;
        private float _previousRight;

        public float MaxStep { get; private set; }
        public float Peak { get; private set; }
        public float LastLeft => _previousLeft;
        public float LastRight => _previousRight;

        public void Feed(float[] buffer)
        {
            for (int i = 0; i + 1 < buffer.Length; i += 2)
            {
                float left = buffer[i];
                float right = buffer[i + 1];
                Peak = MathF.Max(Peak, MathF.Max(MathF.Abs(left), MathF.Abs(right)));
                if (_hasPrevious)
                {
                    MaxStep = MathF.Max(MaxStep, MathF.Max(
                        MathF.Abs(left - _previousLeft), MathF.Abs(right - _previousRight)));
                }

                _previousLeft = left;
                _previousRight = right;
                _hasPrevious = true;
            }
        }
    }
}
