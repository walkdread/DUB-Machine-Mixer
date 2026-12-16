using DubStemMix.Core.Dsp;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Tests;

public class DspTests
{
    [Fact]
    public void Delay_line_reads_whole_and_fractional_taps()
    {
        var line = new DelayLine(64);
        for (int i = 1; i <= 10; i++)
        {
            line.Write(i);
        }

        Assert.Equal(10, line.Tap(1), 6);
        Assert.Equal(9, line.Tap(2), 6);
        Assert.Equal(8.5f, line.TapFractional(2.5f), 5);
    }

    [Fact]
    public void Soft_clip_is_odd_and_bounded()
    {
        Assert.Equal(0, DspMath.SoftClip(0), 6);
        Assert.Equal(-DspMath.SoftClip(1.7f), DspMath.SoftClip(-1.7f), 6);
        Assert.InRange(DspMath.SoftClip(100), -1, 1);
    }

    [Fact]
    public void Dub_delay_repeats_and_stays_finite()
    {
        var delay = new DubDelay();
        delay.Prepare(48000);
        delay.SetParameters(0.3, 0.55, 0, 0.4, 0.6, 0, 0, false, false, false);

        float peak = 0;
        float early = 0;
        for (int i = 0; i < 48000 * 3; i++)
        {
            float input = i < 48 ? 0.5f : 0;
            delay.Process(input, input, out float left, out float right);
            Assert.True(float.IsFinite(left) && float.IsFinite(right));
            if (i < 4800)
            {
                early = MathF.Max(early, MathF.Abs(left));
            }

            peak = MathF.Max(peak, MathF.Abs(left));
        }

        Assert.True(early < 1e-5f, $"the delay leaked before its time: {early}");
        Assert.True(peak > 0.01f, "the delay produced no repeats");
        Assert.True(peak <= 1.5f, $"the delay is unstable: {peak}");
    }

    [Fact]
    public void Plate_reverb_is_stable_and_produces_a_tail()
    {
        var reverb = new PlateReverb();
        reverb.Prepare(48000);
        reverb.SetParameters(0.7, 0.4, 0.1, 0.55, 0.65);

        float energy = 0;
        for (int i = 0; i < 48000 * 2; i++)
        {
            float input = i < 16 ? 1f : 0;
            reverb.Process(input, input, out float left, out float right);
            Assert.True(float.IsFinite(left) && float.IsFinite(right));
            energy += left * left + right * right;
        }

        Assert.True(energy > 1e-4f, "the reverb is silent");
        Assert.True(energy < 1000f, "the reverb is unstable");
    }

    [Fact]
    public void Phaser_and_flanger_are_finite()
    {
        var phaser = new Phaser();
        phaser.Prepare(48000);
        phaser.SetParameters(0.35, 0.75, 0.74, 0.5, 0.5);
        var flanger = new Flanger();
        flanger.Prepare(48000);
        flanger.SetParameters(0.4, 0.5, 0.45);

        for (int i = 0; i < 48000; i++)
        {
            float input = 0.3f * MathF.Sin(2 * MathF.PI * 440 * i / 48000f);
            phaser.Process(input, -input, out float pl, out float pr);
            flanger.Process(input, -input, out float fl, out float fr);
            Assert.True(float.IsFinite(pl) && float.IsFinite(pr));
            Assert.True(float.IsFinite(fl) && float.IsFinite(fr));
        }
    }

    [Fact]
    public void Limiter_keeps_the_ceiling_and_reports_the_peak()
    {
        var limiter = new Limiter();
        limiter.Prepare(48000);
        float max = 0;

        for (int i = 0; i < 48000; i++)
        {
            float input = i is >= 1000 and < 1200 ? 2f : 0.4f * MathF.Sin(2 * MathF.PI * 220 * i / 48000f);
            limiter.Process(input, input, out float left, out float right, bypass: false);
            Assert.True(float.IsFinite(left) && float.IsFinite(right));
            max = MathF.Max(max, MathF.Max(MathF.Abs(left), MathF.Abs(right)));
        }

        Assert.InRange(max, 0f, 0.9f);
        Assert.True(limiter.GainReductionDb > 3f);
        Assert.True(limiter.MaxPeakDb > 0f);
    }

    [Fact]
    public void Bypassed_limiter_returns_to_unity_without_dropping_the_delay()
    {
        var limiter = new Limiter();
        limiter.Prepare(48000);
        for (int i = 0; i < 480; i++)
        {
            limiter.Process(0.2f, 0.2f, out _, out _, bypass: true);
        }

        Assert.Equal(1f, limiter.LastGain, 3);
    }

    [Fact]
    public void Master_chain_kills_silence_the_band_and_limiter_is_finite()
    {
        var master = new MasterChain();
        master.Prepare(48000);
        master.SetParameters(0, 0, 0, 0, 0, 0, true);
        var left = new float[960];
        var right = new float[960];
        for (int i = 0; i < left.Length; i++)
        {
            left[i] = 0.5f * MathF.Sin(2 * MathF.PI * 1000 * i / 48000f);
            right[i] = left[i];
        }

        master.ProcessBlock(left, right, left.Length, 1f);

        float peak = left.Max(MathF.Abs);
        Assert.True(peak < 0.01f, $"the kills did not silence the master: {peak}");
        Assert.True(float.IsFinite(master.GainReductionDb));
    }

    [Fact]
    public void Dubplate_darkens_high_frequencies_instead_of_acting_as_a_static_gain()
    {
        float low = MasterToneLevel(100, dubplate: 1);
        float high = MasterToneLevel(10000, dubplate: 1);

        Assert.True(low > 0.01f, $"the low tone is missing: {low}");
        Assert.True(high < low * 0.5f, $"dubplate did not filter the high tone: low {low}, high {high}");
    }

    private static float MasterToneLevel(float frequency, double dubplate)
    {
        var master = new MasterChain();
        master.Prepare(48000);
        master.SetParameters(0, 1, 1, 1, dubplate, 0, limiterOn: false);
        var left = new float[960];
        var right = new float[960];
        float peak = 0;
        for (int block = 0; block < 80; block++)
        {
            int start = block * 960;
            for (int i = 0; i < 960; i++)
            {
                left[i] = 0.1f * MathF.Sin(2 * MathF.PI * frequency * (start + i) / 48000f);
                right[i] = left[i];
            }

            master.ProcessBlock(left, right, 960, 1f);
            if (block >= 40)
            {
                for (int i = 0; i < 960; i++)
                {
                    peak = MathF.Max(peak, MathF.Abs(left[i]));
                }
            }
        }

        return peak;
    }

    [Fact]
    public void Siren_and_syndrum_are_finite()
    {
        var siren = new Siren();
        siren.Prepare(48000);
        siren.SetParameters(0.5, 0.4, 0);
        siren.Trigger(true);
        var syndrum = new Syndrum();
        syndrum.Prepare(48000);
        syndrum.SetParameters(0.5, 0.5, FXParameterExtensions.Step(2, 3), 120);
        syndrum.Trigger();

        for (int i = 0; i < 48000; i++)
        {
            siren.Process(out float sl, out float sr);
            syndrum.Process(out float dl, out float dr);
            Assert.True(float.IsFinite(sl) && float.IsFinite(sr));
            Assert.True(float.IsFinite(dl) && float.IsFinite(dr));
        }
    }
}
