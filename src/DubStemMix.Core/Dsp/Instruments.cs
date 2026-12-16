using DubStemMix.Core.Models;

namespace DubStemMix.Core.Dsp;

/// <summary>Dub siren of strip 5: a swept oscillator, gated by HOLD or RISE.</summary>
public sealed class Siren
{
    private float _sampleRate = 48000;
    private float _pitch = 474;
    private float _rate = 1.58f;
    private bool _triangle;
    private double _phase;
    private double _lfo;
    private float _envelope;
    private bool _gate;
    private bool _rising;

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        Reset();
    }

    public void SetParameters(double pitchNorm, double rateNorm, double waveNorm)
    {
        _pitch = FXParameter.sirenPitch.Value(pitchNorm);
        _rate = FXParameter.sirenRate.Value(rateNorm);
        _triangle = waveNorm >= 0.5;
    }

    public void Reset()
    {
        _phase = 0;
        _lfo = 0;
        _envelope = 0;
        _gate = false;
        _rising = false;
    }

    public void Trigger(bool on, bool rise = false)
    {
        _gate = on;
        _rising = on && rise;
        if (on)
        {
            _envelope = MathF.Max(_envelope, 0.001f);
        }
    }

    public void Process(out float left, out float right)
    {
        float attack = DspMath.Smooth(0.004f, _sampleRate);
        float release = DspMath.Smooth(0.035f, _sampleRate);
        _envelope += ((_gate ? 1f : 0f) - _envelope) * (_gate ? attack : release);
        _lfo += DspMath.TwoPi * _rate / _sampleRate;
        if (_lfo > DspMath.TwoPi) _lfo -= DspMath.TwoPi;

        float triangle = 1f - 4f * MathF.Abs((float)(_lfo / DspMath.TwoPi) - 0.5f);
        float sweep = _triangle ? triangle : MathF.Sign(MathF.Sin((float)_lfo));
        float rise = _rising ? MathF.Min(1f, (float)(_lfo / DspMath.TwoPi)) : 0;
        float frequency = _pitch * (0.72f + 0.45f * sweep + 0.55f * rise);
        _phase += DspMath.TwoPi * frequency / _sampleRate;
        if (_phase > DspMath.TwoPi) _phase -= DspMath.TwoPi;

        float sample = MathF.Sin((float)_phase) * 0.24f * _envelope;
        left = sample;
        right = sample;
    }
}

/// <summary>Syndrum of strip 6: a pitched drum with a decaying envelope and an optional roll.</summary>
public sealed class Syndrum
{
    private float _sampleRate = 48000;
    private float _pitch = 310;
    private float _decay = 0.35f;
    private float _bpm = 120;
    private double _rollBeats = 0.25;
    private double _phase;
    private float _envelope;
    private float _velocity;
    private float _age;
    private float _rollTimer;
    private bool _rollHeld;

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        Reset();
    }

    public void SetParameters(double pitchNorm, double decayNorm, double rollNorm, double bpm)
    {
        _pitch = FXParameter.syndrumPitch.Value(pitchNorm);
        _decay = FXParameter.syndrumDecay.Value(decayNorm);
        int rollIndex = Math.Clamp((int)(rollNorm * FXParameterExtensions.RollDivisions.Length), 0,
            FXParameterExtensions.RollDivisions.Length - 1);
        _rollBeats = FXParameterExtensions.RollDivisions[rollIndex].Beats;
        _bpm = (float)Math.Clamp(bpm, 30, 300);
    }

    public void Reset()
    {
        _phase = 0;
        _envelope = 0;
        _velocity = 0;
        _age = 0;
        _rollTimer = 0;
        _rollHeld = false;
    }

    public void Trigger()
    {
        _envelope = 1f;
        _velocity = 1f;
        _age = 0;
        _phase = 0;
    }

    public void SetRoll(bool held)
    {
        _rollHeld = held;
        if (held)
        {
            Trigger();
            _rollTimer = 0;
        }
    }

    public void Process(out float left, out float right)
    {
        if (_rollHeld)
        {
            float interval = (float)(60.0 / _bpm * _rollBeats);
            _rollTimer += 1f / _sampleRate;
            if (_rollTimer >= interval)
            {
                _rollTimer -= interval;
                Trigger();
            }
        }

        _age += 1f / _sampleRate;
        float envelope = _envelope * MathF.Exp(-_age / MathF.Max(0.02f, _decay));
        float pitchEnvelope = _pitch * (1f + 1.8f * MathF.Exp(-_age / 0.035f));
        _phase += DspMath.TwoPi * pitchEnvelope / _sampleRate;
        if (_phase > DspMath.TwoPi) _phase -= DspMath.TwoPi;
        float sample = MathF.Sin((float)_phase) * envelope * 0.34f * _velocity;
        left = sample;
        right = sample;
    }
}
