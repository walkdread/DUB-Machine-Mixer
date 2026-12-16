using DubStemMix.Core.Models;

namespace DubStemMix.Core.Dsp;

/// <summary>
/// Dattorro plate reverb ("Effect Design, Part 1", JAES 1997): mono input, stereo output, 100% wet.
/// The article's lengths are for 29,761 Hz and are scaled to the current rate. A spring model uses
/// shorter, more modulated tanks and a brighter tone; both share the same topology.
/// </summary>
public sealed class PlateReverb
{
    private const double ReferenceRate = 29761.0;
    private static readonly int[] InputAllpassLengths = [142, 107, 379, 277];
    private static readonly float[] InputAllpassGains = [0.75f, 0.75f, 0.625f, 0.625f];
    private static readonly int[][] HalfLengths = [[672, 4453, 1800, 3720], [908, 4217, 2656, 3163]];
    private static readonly int[] TapsL = [266, 2974, 1913, 1996, 1990, 187, 1066];
    private static readonly int[] TapsR = [353, 3627, 1228, 2673, 2111, 335, 121];

    private sealed class TankHalf
    {
        public DelayLine ModAllpass = null!;
        public DelayLine Delay1 = null!;
        public DelayLine Allpass2 = null!;
        public DelayLine Delay2 = null!;
        public int ModAllpassLength;
        public int Delay1Length;
        public int Allpass2Length;
        public int Delay2Length;
        public float Damp;
    }

    private DelayLine _predelay = null!;
    private readonly DelayLine[] _inputAllpass = new DelayLine[4];
    private readonly int[] _inputAllpassLengths = new int[4];
    private readonly TankHalf[] _half = [new TankHalf(), new TankHalf()];
    private readonly int[] _tapsL = new int[7];
    private readonly int[] _tapsR = new int[7];
    private float _excursion;
    private float _bandwidthState;
    private float _lowCutState;
    private readonly float[] _toneState = new float[2];
    private float _decay;
    private float _damping;
    private double _lfoPhase;
    private float _sampleRate = 48000;

    private float _targetDecay;
    private float _targetDamping;
    private float _lowCutA;
    private float _toneA;
    private float _smooth;
    private int _predelaySamples;
    private double _lfoInc;
    private double _decayNorm = 0.7;
    private double _dampingNorm = 0.4;
    private double _predelayNorm = 0.1;
    private double _lowCutNorm = 0.55;
    private double _toneNorm = 0.65;
    private bool _spring;

    public bool IsPrepared => _predelay is not null;

    public void Prepare(float sampleRate, bool spring = false)
    {
        _sampleRate = sampleRate;
        _spring = spring;
        int Scale(int n) => (int)(n * sampleRate / ReferenceRate + 0.5);

        _predelay = new DelayLine((int)(0.26f * sampleRate) + 4);
        for (int i = 0; i < 4; i++)
        {
            _inputAllpassLengths[i] = Scale(InputAllpassLengths[i]);
            _inputAllpass[i] = new DelayLine(_inputAllpassLengths[i] + 4);
        }

        float springScale = spring ? 0.58f : 1f;
        for (int h = 0; h < 2; h++)
        {
            TankHalf tank = _half[h];
            tank.ModAllpassLength = Math.Max(2, (int)(Scale(HalfLengths[h][0]) * springScale));
            tank.Delay1Length = Math.Max(2, (int)(Scale(HalfLengths[h][1]) * springScale));
            tank.Allpass2Length = Math.Max(2, (int)(Scale(HalfLengths[h][2]) * springScale));
            tank.Delay2Length = Math.Max(2, (int)(Scale(HalfLengths[h][3]) * springScale));
            tank.ModAllpass = new DelayLine(tank.ModAllpassLength + 64);
            tank.Delay1 = new DelayLine(tank.Delay1Length + 8);
            tank.Allpass2 = new DelayLine(tank.Allpass2Length + 8);
            tank.Delay2 = new DelayLine(tank.Delay2Length + 8);
            tank.Damp = 0;
        }

        for (int i = 0; i < 7; i++)
        {
            _tapsL[i] = Math.Max(1, (int)(Scale(TapsL[i]) * springScale));
            _tapsR[i] = Math.Max(1, (int)(Scale(TapsR[i]) * springScale));
        }

        _excursion = Math.Max(1, Scale(16));
        _bandwidthState = 0;
        _lowCutState = 0;
        _toneState[0] = _toneState[1] = 0;
        _decay = (float)_decayNorm;
        _damping = (float)_dampingNorm;
        _lfoPhase = 0;
        UpdateBlockTargets();
    }

    public void SetParameters(double decayNorm, double dampingNorm, double predelayNorm, double lowCutNorm,
        double toneNorm, bool spring = false)
    {
        _decayNorm = Math.Clamp(decayNorm, 0, 1);
        _dampingNorm = Math.Clamp(dampingNorm, 0, 1);
        _predelayNorm = Math.Clamp(predelayNorm, 0, 1);
        _lowCutNorm = Math.Clamp(lowCutNorm, 0, 1);
        _toneNorm = Math.Clamp(toneNorm, 0, 1);
        if (spring != _spring && _predelay is not null)
        {
            Prepare(_sampleRate, spring);
            return;
        }

        UpdateBlockTargets();
    }

    private void UpdateBlockTargets()
    {
        float sr = _sampleRate;
        _targetDecay = Math.Clamp((float)FXParameter.reverbDecay.Value(_decayNorm), 0f, 0.98f);
        _targetDamping = Math.Clamp((float)_dampingNorm * 0.95f, 0f, 0.95f);
        _predelaySamples = (int)(Math.Clamp(
            (float)FXParameter.reverbPredelay.Value(_predelayNorm), 0f, 0.25f) * sr) + 1;
        _lowCutA = DspMath.Smooth(1f / (DspMath.TwoPi * Math.Clamp(
            (float)FXParameter.reverbLowCut.Value(_lowCutNorm), 10f, 2000f)), sr);
        _toneA = DspMath.Smooth(1f / (DspMath.TwoPi * Math.Clamp(
            (float)FXParameter.reverbTone.Value(_toneNorm), 500f, 20000f)), sr);
        _smooth = DspMath.Smooth(0.05f, sr);
        _lfoInc = DspMath.TwoPi * (_spring ? 2.3 : 0.7) / sr;
    }

    public void Reset()
    {
        if (_predelay is null) return;
        _predelay.Clear();
        foreach (DelayLine line in _inputAllpass) line.Clear();
        foreach (TankHalf tank in _half)
        {
            tank.ModAllpass.Clear();
            tank.Delay1.Clear();
            tank.Allpass2.Clear();
            tank.Delay2.Clear();
            tank.Damp = 0;
        }

        _bandwidthState = _lowCutState = 0;
        _toneState[0] = _toneState[1] = 0;
        _lfoPhase = 0;
    }

    private static void TankHalfProcess(TankHalf tank, float x, float decay, float damping, float diffusion2,
        float mod)
    {
        float d = tank.ModAllpass.TapFractional(tank.ModAllpassLength + mod);
        float v = x + 0.7f * d;
        tank.ModAllpass.Write(v);
        float y = d - 0.7f * v;

        float out1 = tank.Delay1.Tap(tank.Delay1Length);
        tank.Delay1.Write(y);

        tank.Damp = out1 * (1f - damping) + tank.Damp * damping;

        float d2 = tank.Allpass2.Tap(tank.Allpass2Length);
        float v2 = tank.Damp * decay - diffusion2 * d2;
        tank.Allpass2.Write(v2);
        tank.Delay2.Write(d2 + diffusion2 * v2);
    }

    public void Process(float inL, float inR, out float outL, out float outR)
    {
        if (_predelay is null)
        {
            outL = outR = 0;
            return;
        }

        _decay += (_targetDecay - _decay) * _smooth;
        _damping += (_targetDamping - _damping) * _smooth;
        float diffusion2 = Math.Clamp(_decay + 0.15f, 0.25f, 0.5f);

        float x = 0.5f * (inL + inR);
        _lowCutState += _lowCutA * (x - _lowCutState);
        x -= _lowCutState;

        float delayed = _predelay.Tap(_predelaySamples);
        _predelay.Write(x);
        _bandwidthState += 0.9995f * (delayed - _bandwidthState);
        x = _bandwidthState;

        for (int i = 0; i < 4; i++)
        {
            float d = _inputAllpass[i].Tap(_inputAllpassLengths[i]);
            float v = x - InputAllpassGains[i] * d;
            _inputAllpass[i].Write(v);
            x = d + InputAllpassGains[i] * v;
        }

        _lfoPhase += _lfoInc;
        if (_lfoPhase > DspMath.TwoPi) _lfoPhase -= DspMath.TwoPi;
        float modL = _excursion * 0.5f * (1f + MathF.Sin((float)_lfoPhase));
        float modR = _excursion * 0.5f * (1f + MathF.Cos((float)_lfoPhase));

        TankHalf left = _half[0];
        TankHalf right = _half[1];
        float fromL = left.Delay2.Tap(left.Delay2Length);
        float fromR = right.Delay2.Tap(right.Delay2Length);
        TankHalfProcess(left, x + _decay * fromR, _decay, _damping, diffusion2, modL);
        TankHalfProcess(right, x + _decay * fromL, _decay, _damping, diffusion2, modR);

        int[] a = _tapsL;
        int[] b = _tapsR;
        float wetL = 0.6f * (right.Delay1.Tap(a[0]) + right.Delay1.Tap(a[1]) - right.Allpass2.Tap(a[2])
                            + right.Delay2.Tap(a[3]) - left.Delay1.Tap(a[4]) - left.Allpass2.Tap(a[5])
                            - left.Delay2.Tap(a[6]));
        float wetR = 0.6f * (left.Delay1.Tap(b[0]) + left.Delay1.Tap(b[1]) - left.Allpass2.Tap(b[2])
                            + left.Delay2.Tap(b[3]) - right.Delay1.Tap(b[4]) - right.Allpass2.Tap(b[5])
                            - right.Delay2.Tap(b[6]));

        _toneState[0] += _toneA * (wetL - _toneState[0]);
        _toneState[1] += _toneA * (wetR - _toneState[1]);
        outL = _toneState[0];
        outR = _toneState[1];
    }
}
