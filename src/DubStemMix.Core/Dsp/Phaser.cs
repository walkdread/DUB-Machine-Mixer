using DubStemMix.Core.Models;

namespace DubStemMix.Core.Dsp;

/// <summary>
/// Bi-Phase style phaser: two six-stage phasers in series per channel, strong resonance held by
/// saturation, a sweep up to ±2.5 octaves, and a phase offset between left and right. 100% wet:
/// it lives on a send bus, and its sum with the dry strip signal is what digs the notches.
/// </summary>
public sealed class Phaser
{
    private const int Stages = 12;
    private readonly AllPass1[,] _stages = new AllPass1[2, Stages];
    private readonly float[] _feedbackState = new float[2];
    private float _sampleRate = 48000;
    private double _phase;
    private float _rate;
    private float _depth;
    private float _feedback;
    private float _center;
    private float _stereo;

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        Reset();
    }

    public void SetParameters(double rateNorm, double depthNorm, double feedbackNorm, double centerNorm,
        double stereoNorm)
    {
        _rate = FXParameter.phaserRate.Value(rateNorm);
        _depth = (float)Math.Clamp(depthNorm, 0, 1);
        _feedback = (float)FXParameter.phaserFeedback.Value(feedbackNorm);
        _center = FXParameter.phaserCenter.Value(centerNorm);
        _stereo = (float)Math.Clamp(stereoNorm, 0, 1);
    }

    public void Reset()
    {
        for (int c = 0; c < 2; c++)
        {
            for (int s = 0; s < Stages; s++)
            {
                _stages[c, s].Clear();
            }

            _feedbackState[c] = 0;
        }

        _phase = 0;
    }

    public void Process(float inL, float inR, out float outL, out float outR)
    {
        _phase += DspMath.TwoPi * _rate / _sampleRate;
        if (_phase > DspMath.TwoPi) _phase -= DspMath.TwoPi;
        float lfo = MathF.Sin((float)_phase);
        float offset = _stereo * DspMath.Pi * 0.5f;
        outL = ProcessChannel(0, inL, lfo);
        outR = ProcessChannel(1, inR, MathF.Sin((float)_phase + offset));
    }

    private float ProcessChannel(int channel, float input, float lfo)
    {
        float frequency = _center * MathF.Pow(2f, _depth * lfo * 2.5f);
        for (int stage = 0; stage < Stages; stage++)
        {
            _stages[channel, stage].SetFrequency(frequency, _sampleRate);
        }

        float x = input + _feedback * _feedbackState[channel];
        x = DspMath.SoftClip(x);
        for (int stage = 0; stage < Stages; stage++)
        {
            x = _stages[channel, stage].Process(x);
        }

        _feedbackState[channel] = x;
        return x;
    }
}

/// <summary>Tape flanger: short modulated delay, feedback, 100% wet.</summary>
public sealed class Flanger
{
    private DelayLine _lineL = null!;
    private DelayLine _lineR = null!;
    private float _sampleRate = 48000;
    private double _phase;
    private float _rate = 0.3f;
    private float _depth = 0.5f;
    private float _feedback = 0.45f;

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        _lineL = new DelayLine((int)(0.03f * sampleRate) + 8);
        _lineR = new DelayLine((int)(0.03f * sampleRate) + 8);
        Reset();
    }

    public void SetParameters(double rateNorm, double depthNorm, double feedbackNorm)
    {
        _rate = 0.05f + (float)rateNorm * 1.95f;
        _depth = (float)Math.Clamp(depthNorm, 0, 1);
        _feedback = Math.Clamp((float)feedbackNorm, 0, 1) * 0.92f;
    }

    public void Reset()
    {
        _lineL?.Clear();
        _lineR?.Clear();
        _phase = 0;
    }

    public void Process(float inL, float inR, out float outL, out float outR)
    {
        if (_lineL is null)
        {
            outL = outR = 0;
            return;
        }

        _phase += DspMath.TwoPi * _rate / _sampleRate;
        if (_phase > DspMath.TwoPi) _phase -= DspMath.TwoPi;
        float mod = 0.5f + 0.5f * MathF.Sin((float)_phase);
        float delay = (2f + _depth * 8f) * 0.001f * _sampleRate * (0.4f + 0.6f * mod);
        float readL = _lineL.TapFractional(delay);
        float readR = _lineR.TapFractional(delay);
        outL = readL;
        outR = readR;
        _lineL.Write(DspMath.SoftClip(inL + readL * _feedback));
        _lineR.Write(DspMath.SoftClip(inR + readR * _feedback));
    }
}
