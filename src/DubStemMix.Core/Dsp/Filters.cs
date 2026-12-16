namespace DubStemMix.Core.Dsp;

/// <summary>One-pole low-pass; the matching high-pass is <c>x - lowpass(x)</c>.</summary>
public struct OnePole
{
    private float _a;
    private float _state;

    public void SetCutoff(float hz, float sampleRate)
    {
        hz = Math.Clamp(hz, 1f, sampleRate * 0.499f);
        _a = MathF.Exp(-DspMath.TwoPi * hz / sampleRate);
    }

    public float LowPass(float x)
    {
        _state += (1f - _a) * (x - _state);
        return _state;
    }

    public float HighPass(float x) => x - LowPass(x);

    public void Clear() => _state = 0;
}

/// <summary>RBJ biquad, Direct Form II transposed, stereo state.</summary>
public sealed class Biquad
{
    private float _b0 = 1, _b1, _b2, _a1, _a2;
    private float _z1L, _z2L, _z1R, _z2R;

    public void Clear()
    {
        _z1L = _z2L = _z1R = _z2R = 0;
    }

    public void SetPeaking(float hz, float q, float gainDb, float sampleRate)
    {
        double a = Math.Pow(10, gainDb / 40);
        double w0 = 2 * Math.PI * Math.Clamp(hz, 10, sampleRate * 0.49) / sampleRate;
        double alpha = Math.Sin(w0) / (2 * Math.Max(0.05, q));
        double a0 = 1 + alpha / a;
        _b0 = (float)((1 + alpha * a) / a0);
        _b1 = (float)((-2 * Math.Cos(w0)) / a0);
        _b2 = (float)((1 - alpha * a) / a0);
        _a1 = (float)((-2 * Math.Cos(w0)) / a0);
        _a2 = (float)((1 - alpha / a) / a0);
    }

    public void SetLowShelf(float hz, float gainDb, float sampleRate)
    {
        double a = Math.Pow(10, gainDb / 40);
        double w0 = 2 * Math.PI * Math.Clamp(hz, 10, sampleRate * 0.49) / sampleRate;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double beta = Math.Sqrt(a) / 1.0;
        double a0 = (a + 1) + (a - 1) * cos + beta * sin;
        _b0 = (float)(a * ((a + 1) - (a - 1) * cos + beta * sin) / a0);
        _b1 = (float)(2 * a * ((a - 1) - (a + 1) * cos) / a0);
        _b2 = (float)(a * ((a + 1) - (a - 1) * cos - beta * sin) / a0);
        _a1 = (float)(-2 * ((a - 1) + (a + 1) * cos) / a0);
        _a2 = (float)(((a + 1) + (a - 1) * cos - beta * sin) / a0);
    }

    public void SetHighShelf(float hz, float gainDb, float sampleRate)
    {
        double a = Math.Pow(10, gainDb / 40);
        double w0 = 2 * Math.PI * Math.Clamp(hz, 10, sampleRate * 0.49) / sampleRate;
        double cos = Math.Cos(w0);
        double sin = Math.Sin(w0);
        double beta = Math.Sqrt(a) / 1.0;
        double a0 = (a + 1) - (a - 1) * cos + beta * sin;
        _b0 = (float)(a * ((a + 1) + (a - 1) * cos + beta * sin) / a0);
        _b1 = (float)(-2 * a * ((a - 1) + (a + 1) * cos) / a0);
        _b2 = (float)(a * ((a + 1) + (a - 1) * cos - beta * sin) / a0);
        _a1 = (float)(2 * ((a - 1) - (a + 1) * cos) / a0);
        _a2 = (float)(((a + 1) - (a - 1) * cos - beta * sin) / a0);
    }

    public void SetLowPass(float hz, float q, float sampleRate)
    {
        double w0 = 2 * Math.PI * Math.Clamp(hz, 5, sampleRate * 0.49) / sampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * Math.Max(0.05, q));
        double a0 = 1 + alpha;
        _b0 = (float)((1 - cos) / 2 / a0);
        _b1 = (float)((1 - cos) / a0);
        _b2 = _b0;
        _a1 = (float)(-2 * cos / a0);
        _a2 = (float)((1 - alpha) / a0);
    }

    public void SetHighPass(float hz, float q, float sampleRate)
    {
        double w0 = 2 * Math.PI * Math.Clamp(hz, 5, sampleRate * 0.49) / sampleRate;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2 * Math.Max(0.05, q));
        double a0 = 1 + alpha;
        _b0 = (float)((1 + cos) / 2 / a0);
        _b1 = (float)(-(1 + cos) / a0);
        _b2 = _b0;
        _a1 = (float)(-2 * cos / a0);
        _a2 = (float)((1 - alpha) / a0);
    }

    public float ProcessLeft(float x)
    {
        float y = _b0 * x + _z1L;
        _z1L = _b1 * x - _a1 * y + _z2L;
        _z2L = _b2 * x - _a2 * y;
        return y;
    }

    public float ProcessRight(float x)
    {
        float y = _b0 * x + _z1R;
        _z1R = _b1 * x - _a1 * y + _z2R;
        _z2R = _b2 * x - _a2 * y;
        return y;
    }
}

/// <summary>First-order all-pass used by the phaser; coefficient from a center frequency.</summary>
public struct AllPass1
{
    private float _g;
    private float _state;

    public void SetFrequency(float hz, float sampleRate)
    {
        float t = MathF.Tan(DspMath.Pi * Math.Clamp(hz, 20, sampleRate * 0.49f) / sampleRate);
        _g = (1f - t) / (1f + t);
    }

    public float Process(float x)
    {
        float y = -_g * x + _state;
        _state = x + _g * y;
        return y;
    }

    public void Clear() => _state = 0;
}
