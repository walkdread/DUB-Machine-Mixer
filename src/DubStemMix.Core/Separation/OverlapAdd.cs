namespace DubStemMix.Core.Separation;

/// <summary>
/// The fixed htdemucs chunk layout: 343,980 samples per model call, a quarter-chunk overlap and a
/// linear ramp on each side. The ramp never reaches zero, so every sample of the song has a weight.
/// </summary>
public static class OverlapAdd
{
    public const int ModelFrames = 343_980;
    public const int Overlap = ModelFrames / 4;
    public const int Stride = ModelFrames - Overlap;

    public static int ChunkCount(long totalFrames)
    {
        if (totalFrames <= 0) return 1;
        return (int)Math.Max(1, (totalFrames + Stride - 1) / Stride);
    }

    public static int ChunkStart(int chunk) => checked(chunk * Stride);

    public static int ChunkLength(long totalFrames, int chunk)
    {
        long start = (long)chunk * Stride;
        return (int)Math.Clamp(totalFrames - start, 0, ModelFrames);
    }

    public static float WindowWeight(int index)
    {
        if (index < 0 || index >= ModelFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        if (index < Overlap)
        {
            return (index + 1f) / Overlap;
        }

        if (index >= ModelFrames - Overlap)
        {
            return (ModelFrames - index) / (float)Overlap;
        }

        return 1f;
    }

    public static float[] BuildWindow()
    {
        var window = new float[ModelFrames];
        for (int i = 0; i < Overlap; i++)
        {
            float ramp = (i + 1f) / Overlap;
            window[i] = ramp;
            window[ModelFrames - 1 - i] = ramp;
        }

        for (int i = Overlap; i < ModelFrames - Overlap; i++)
        {
            window[i] = 1f;
        }

        return window;
    }
}

/// <summary>Accumulates one stem's windowed chunks and normalizes by the summed window at the end.</summary>
public sealed class StemAccumulator
{
    private readonly float[] _left;
    private readonly float[] _right;
    private readonly float[] _weights;
    private readonly float[] _window;

    public StemAccumulator(long frames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frames, int.MaxValue);

        int count = (int)frames;
        _left = new float[count];
        _right = new float[count];
        _weights = new float[count];
        _window = OverlapAdd.BuildWindow();
    }

    public int Frames => _left.Length;
    public bool Normalized { get; private set; }

    public void Add(ReadOnlySpan<float> left, ReadOnlySpan<float> right, long start, int length)
    {
        if (Normalized) throw new InvalidOperationException("The accumulator is already normalized");
        if (start < 0 || start > _left.Length) throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > OverlapAdd.ModelFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        if (start + length > _left.Length) throw new ArgumentOutOfRangeException(nameof(length));
        if (left.Length < length) throw new ArgumentException("Not enough left samples", nameof(left));
        if (right.Length < length) throw new ArgumentException("Not enough right samples", nameof(right));

        int offset = (int)start;
        for (int i = 0; i < length; i++)
        {
            float l = left[i];
            float r = right[i];
            if (!float.IsFinite(l) || !float.IsFinite(r))
            {
                throw new InvalidDataException("The separation model produced invalid audio");
            }

            float weight = _window[i];
            _left[offset + i] += l * weight;
            _right[offset + i] += r * weight;
            _weights[offset + i] += weight;
        }
    }

    public void Normalize()
    {
        if (Normalized) return;

        for (int i = 0; i < _left.Length; i++)
        {
            float weight = MathF.Max(_weights[i], 1e-8f);
            _left[i] /= weight;
            _right[i] /= weight;
        }

        Normalized = true;
    }

    public StereoAudio TakeAudio(int sampleRate)
    {
        Normalize();
        return new StereoAudio(_left, _right, sampleRate);
    }
}
