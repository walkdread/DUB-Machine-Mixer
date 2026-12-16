using DubStemMix.Core.Models;

namespace DubStemMix.Core.Dsp;

/// <summary>Master chain: high-pass, three kills, dubplate colour, crackle and the safety limiter.</summary>
public sealed class MasterChain
{
    private const float KillLowHz = 200f;
    private const float KillHighHz = 2500f;
    private const float ButterworthQ = 0.70710678f;

    private readonly Biquad _highPass = new();

    // Linkwitz-Riley 24 dB/oct: two cascaded Butterworth biquads per side of each crossover.
    private readonly Biquad _lowLp1 = new();
    private readonly Biquad _lowLp2 = new();
    private readonly Biquad _lowHp1 = new();
    private readonly Biquad _lowHp2 = new();
    private readonly Biquad _highLp1 = new();
    private readonly Biquad _highLp2 = new();
    private readonly Biquad _highHp1 = new();
    private readonly Biquad _highHp2 = new();
    private OnePole _dubplate;
    private readonly Limiter _limiter = new();
    private float _sampleRate = 48000;
    private float _highPassHz = 20;
    private float _bassGain = 1;
    private float _midGain = 1;
    private float _topGain = 1;
    private float _bassTarget = 1;
    private float _midTarget = 1;
    private float _topTarget = 1;
    private float _gainSmooth;
    private bool _killGainsInitialized;
    private float _dubplateAmount;
    private float _dubplateDrive = 1;
    private float _crackle;
    private bool _limiterOn = true;
    private uint _noiseState = 0x12345678;

    public float GainReductionDb => _limiter.GainReductionDb;
    public float MaxPeakDb => _limiter.MaxPeakDb;
    public float PeakL { get; private set; }
    public float PeakR { get; private set; }
    public bool LimiterOn
    {
        get => _limiterOn;
        set => _limiterOn = value;
    }

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        _limiter.Prepare(sampleRate);
        _highPassHz = -1;
        _bassGain = _midGain = _topGain = 1;
        _bassTarget = _midTarget = _topTarget = 1;
        _killGainsInitialized = false;
        _gainSmooth = DspMath.Smooth(0.02f, sampleRate);
        _dubplateAmount = -1;
        _dubplate.SetCutoff(8000, sampleRate);

        _highPass.Clear();
        foreach (Biquad band in new[]
                 {
                     _lowLp1, _lowLp2, _lowHp1, _lowHp2,
                     _highLp1, _highLp2, _highHp1, _highHp2,
                 })
        {
            band.Clear();
        }

        _lowLp1.SetLowPass(KillLowHz, ButterworthQ, sampleRate);
        _lowLp2.SetLowPass(KillLowHz, ButterworthQ, sampleRate);
        _lowHp1.SetHighPass(KillLowHz, ButterworthQ, sampleRate);
        _lowHp2.SetHighPass(KillLowHz, ButterworthQ, sampleRate);
        _highLp1.SetLowPass(KillHighHz, ButterworthQ, sampleRate);
        _highLp2.SetLowPass(KillHighHz, ButterworthQ, sampleRate);
        _highHp1.SetHighPass(KillHighHz, ButterworthQ, sampleRate);
        _highHp2.SetHighPass(KillHighHz, ButterworthQ, sampleRate);
        PeakL = PeakR = 0;
    }

    public void ResetMeters()
    {
        _limiter.ResetMeters();
        PeakL = PeakR = 0;
    }

    /// <summary>Clears every filter, delay line and limiter state. No allocation: safe on the audio thread.</summary>
    public void Reset()
    {
        _highPass.Clear();
        _lowLp1.Clear();
        _lowLp2.Clear();
        _lowHp1.Clear();
        _lowHp2.Clear();
        _highLp1.Clear();
        _highLp2.Clear();
        _highHp1.Clear();
        _highHp2.Clear();
        _dubplate.Clear();
        _killGainsInitialized = false;
        _noiseState = 0x12345678;
        _limiter.Reset();
    }

    public void ResetGainReduction() => _limiter.ResetGainReduction();

    public void DecayPeaks(int frames)
    {
        if (frames <= 0) return;
        float decay = MathF.Pow(0.86f, frames / 128f);
        PeakL *= decay;
        PeakR *= decay;
    }

    public void SetParameters(double highPassNorm, double killBassNorm, double killMidNorm, double killTopNorm,
        double dubplateNorm, double crackleNorm, bool limiterOn)
    {
        float hz = FXParameter.masterHighPass.Value(highPassNorm);
        if (MathF.Abs(hz - _highPassHz) > 0.5f)
        {
            _highPassHz = hz;
            _highPass.SetHighPass(MathF.Max(20f, hz), ButterworthQ, _sampleRate);
        }

        _bassTarget = FXParameter.killBass.Value(killBassNorm);
        _midTarget = FXParameter.killMid.Value(killMidNorm);
        _topTarget = FXParameter.killTop.Value(killTopNorm);
        if (!_killGainsInitialized)
        {
            _bassGain = _bassTarget;
            _midGain = _midTarget;
            _topGain = _topTarget;
            _killGainsInitialized = true;
        }

        float dubplate = (float)Math.Clamp(dubplateNorm, 0, 1);
        if (MathF.Abs(dubplate - _dubplateAmount) > 0.001f)
        {
            _dubplateAmount = dubplate;
            _dubplateDrive = 1f + 4f * _dubplateAmount;
            _dubplate.SetCutoff(9000f - 6500f * _dubplateAmount, _sampleRate);
        }

        _crackle = (float)Math.Clamp(crackleNorm, 0, 1);
        _limiterOn = limiterOn;
    }

    public void ProcessBlock(float[] left, float[] right, int frames, float masterGain) =>
        ProcessBlock(left, right, 0, frames, masterGain);

    public void ProcessBlock(float[] left, float[] right, int offset, int frames, float masterGain)
    {
        bool killsOpen = _bassTarget >= 0.9999f && _midTarget >= 0.9999f && _topTarget >= 0.9999f
                         && _bassGain >= 0.9999f && _midGain >= 0.9999f && _topGain >= 0.9999f;
        float peakL = 0;
        float peakR = 0;
        for (int i = 0; i < frames; i++)
        {
            int index = offset + i;
            float l = left[index] * masterGain;
            float r = right[index] * masterGain;
            l = _highPass.ProcessLeft(l);
            r = _highPass.ProcessRight(r);

            if (killsOpen)
            {
                _bassGain = _midGain = _topGain = 1;
            }
            else
            {
                _bassGain += (_bassTarget - _bassGain) * _gainSmooth;
                _midGain += (_midTarget - _midGain) * _gainSmooth;
                _topGain += (_topTarget - _topGain) * _gainSmooth;

                float lowL = _lowLp2.ProcessLeft(_lowLp1.ProcessLeft(l));
                float restL = _lowHp2.ProcessLeft(_lowHp1.ProcessLeft(l));
                float midL = _highLp2.ProcessLeft(_highLp1.ProcessLeft(restL));
                float highL = _highHp2.ProcessLeft(_highHp1.ProcessLeft(restL));
                l = lowL * _bassGain + midL * _midGain + highL * _topGain;

                float lowR = _lowLp2.ProcessRight(_lowLp1.ProcessRight(r));
                float restR = _lowHp2.ProcessRight(_lowHp1.ProcessRight(r));
                float midR = _highLp2.ProcessRight(_highLp1.ProcessRight(restR));
                float highR = _highHp2.ProcessRight(_highHp1.ProcessRight(restR));
                r = lowR * _bassGain + midR * _midGain + highR * _topGain;
            }

            if (_dubplateAmount > 0.001f)
            {
                l = DspMath.SoftClip(_dubplate.LowPass(l) * _dubplateDrive) / _dubplateDrive;
                r = DspMath.SoftClip(_dubplate.LowPass(r) * _dubplateDrive) / _dubplateDrive;
            }

            if (_crackle > 0.001f)
            {
                _noiseState = _noiseState * 1664525u + 1013904223u;
                if ((_noiseState & 0xFFFF) < (uint)(_crackle * 180f))
                {
                    float click = ((_noiseState >> 8) & 0xFFFF) / 32768f - 1f;
                    float amount = _crackle * 0.02f;
                    l += click * amount;
                    r += click * amount * 0.8f;
                }
            }

            _limiter.Process(l, r, out l, out r, !_limiterOn);
            left[index] = l;
            right[index] = r;
            peakL = MathF.Max(peakL, MathF.Abs(l));
            peakR = MathF.Max(peakR, MathF.Abs(r));
        }

        PeakL = MathF.Max(PeakL * 0.86f, peakL);
        PeakR = MathF.Max(PeakR * 0.86f, peakR);
    }
}
