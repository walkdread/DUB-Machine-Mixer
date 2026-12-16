namespace DubStemMix.Core.Dsp;

/// <summary>A fixed-size circular delay line. No allocation once constructed.</summary>
public sealed class DelayLine
{
    private readonly float[] _buffer;
    private readonly int _mask;
    private int _write;

    public DelayLine(int length)
    {
        int size = 1;
        while (size < Math.Max(2, length))
        {
            size <<= 1;
        }

        _buffer = new float[size];
        _mask = size - 1;
    }

    public int Length => _buffer.Length;
    public int MaxDelay => _buffer.Length - 2;

    public void Clear() => Array.Clear(_buffer);

    public void Write(float value)
    {
        _buffer[_write] = DspMath.NextDenormal(value);
        _write = (_write + 1) & _mask;
    }

    /// <summary>Reads the sample written <paramref name="delay"/> samples ago (delay = 1 is the last one).</summary>
    public float Tap(int delay)
    {
        delay = Math.Clamp(delay, 1, _buffer.Length - 1);
        return _buffer[(_write - delay) & _mask];
    }

    /// <summary>Linear interpolation between two whole-sample taps.</summary>
    public float TapFractional(float delay)
    {
        delay = Math.Clamp(delay, 1f, MaxDelay);
        int whole = (int)delay;
        float fraction = delay - whole;
        int read = (_write - whole) & _mask;
        int next = (read - 1) & _mask;
        return _buffer[read] + (_buffer[next] - _buffer[read]) * fraction;
    }
}
