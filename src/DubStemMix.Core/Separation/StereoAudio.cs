namespace DubStemMix.Core.Separation;

/// <summary>Planar stereo audio at the model's 44.1 kHz rate.</summary>
public sealed class StereoAudio
{
    public StereoAudio(float[] left, float[] right, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Length != right.Length) throw new ArgumentException("Channels must have the same length");
        if (left.Length == 0) throw new ArgumentException("The audio is empty", nameof(left));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        Left = left;
        Right = right;
        SampleRate = sampleRate;
    }

    public float[] Left { get; }
    public float[] Right { get; }
    public int SampleRate { get; }
    public int Frames => Left.Length;
    public double Duration => Frames / (double)SampleRate;
}
