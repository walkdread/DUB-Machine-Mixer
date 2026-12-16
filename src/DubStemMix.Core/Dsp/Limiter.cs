namespace DubStemMix.Core.Dsp;

/// <summary>
/// Master safety limiter: 2 ms look-ahead, stereo linked, ceiling −1 dBFS. The gain request is held at
/// its minimum over the window and averaged over the same window, so the gain is already low enough
/// when the peak leaves the delay line. Release is quick after an isolated peak and slow while the
/// limiter keeps working. Switched off, the gain returns to unity but the delay stays: no click.
/// </summary>
public sealed class Limiter
{
    private const int Ring = 256;
    private const float LookaheadSeconds = 0.002f;
    private const float Ceiling = 0.891250938f;
    private const float ReleaseFast = 0.05f;
    private const float ReleaseSlow = 0.6f;
    private const float SustainTime = 0.5f;

    private readonly float[] _delayL = new float[Ring];
    private readonly float[] _delayR = new float[Ring];
    private readonly float[] _minValue = new float[Ring];
    private readonly long[] _minTime = new long[Ring];
    private readonly float[] _held = new float[Ring];
    private int _length = 96;
    private int _write;
    private long _count;
    private int _minHead;
    private int _minSize;
    private double _heldSum;
    private float _gain = 1;
    private float _sustained;
    private float _sampleRate = 48000;
    private float _fast;
    private float _slow;
    private float _sustain;
    private float _lowest = 1;

    public float GainReductionDb { get; private set; }
    public float MaxPeakDb { get; private set; } = -120;
    public float LastGain { get; private set; } = 1;

    public void Prepare(float sampleRate)
    {
        _sampleRate = sampleRate;
        _length = Math.Clamp((int)MathF.Round(LookaheadSeconds * sampleRate), 1, Ring - 1);
        Array.Clear(_delayL);
        Array.Clear(_delayR);
        Array.Clear(_minValue);
        Array.Clear(_minTime);
        Array.Fill(_held, 1f);
        _write = 0;
        _count = 0;
        _minHead = 0;
        _minSize = 0;
        _heldSum = _length;
        _gain = 1;
        _sustained = 0;
        _lowest = 1;
        GainReductionDb = 0;
        MaxPeakDb = -120;
        _fast = DspMath.Smooth(ReleaseFast, sampleRate);
        _slow = DspMath.Smooth(ReleaseSlow, sampleRate);
        _sustain = DspMath.Smooth(SustainTime, sampleRate);
    }

    public void ResetMeters()
    {
        GainReductionDb = 0;
        MaxPeakDb = -120;
    }

    /// <summary>Clears the look-ahead delay, gain and hold state without touching the meters.</summary>
    public void Reset()
    {
        Array.Clear(_delayL);
        Array.Clear(_delayR);
        Array.Clear(_minValue);
        Array.Clear(_minTime);
        Array.Fill(_held, 1f);
        _write = 0;
        _count = 0;
        _minHead = 0;
        _minSize = 0;
        _heldSum = _length;
        _gain = 1;
        _sustained = 0;
        _lowest = 1;
        LastGain = 1;
    }

    public void ResetGainReduction()
    {
        GainReductionDb = 0;
        _lowest = 1f;
    }

    private float Hold(float request)
    {
        while (_minSize > 0 && _minValue[(_minHead + _minSize - 1) & (Ring - 1)] >= request)
        {
            _minSize--;
        }

        int back = (_minHead + _minSize) & (Ring - 1);
        _minValue[back] = request;
        _minTime[back] = _count;
        _minSize++;
        while (_minTime[_minHead] <= _count - _length)
        {
            _minHead = (_minHead + 1) & (Ring - 1);
            _minSize--;
        }

        return _minValue[_minHead];
    }

    public void Process(float inL, float inR, out float outL, out float outR, bool bypass)
    {
        float peak = MathF.Max(MathF.Abs(inL), MathF.Abs(inR));
        if (peak > 1e-6f)
        {
            float peakDb = 20f * MathF.Log10(peak);
            if (peakDb > MaxPeakDb) MaxPeakDb = peakDb;
        }

        float request = peak > Ceiling ? Ceiling / peak : 1f;
        float hold = Hold(request);
        int slot = (int)(_count % _length);
        _heldSum += hold - _held[slot];
        _held[slot] = hold;
        float target = (float)(_heldSum / _length);
        if (target > 1f) target = 1f;
        if (bypass) target = 1f;

        if (target < _gain)
        {
            _gain = target;
        }
        else
        {
            _gain += (target - _gain) * (_fast + (_slow - _fast) * _sustained);
        }

        _sustained += ((_gain < 0.97f ? 1f : 0f) - _sustained) * _sustain;
        if (_gain < _lowest) _lowest = _gain;

        _delayL[_write] = inL;
        _delayR[_write] = inR;
        int read = (_write - (_length - 1)) & (Ring - 1);
        outL = _delayL[read] * _gain;
        outR = _delayR[read] * _gain;
        _write = (_write + 1) & (Ring - 1);
        _count++;

        LastGain = _gain;
        if (_lowest < 1f && !bypass)
        {
            float reduction = -20f * MathF.Log10(_lowest);
            if (reduction > GainReductionDb) GainReductionDb = reduction;
        }

        if ((_count & 0xFFF) == 0)
        {
            _lowest = 1f;
        }
    }
}
