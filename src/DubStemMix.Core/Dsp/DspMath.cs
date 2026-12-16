namespace DubStemMix.Core.Dsp;

public static class DspMath
{
    public const float Pi = MathF.PI;
    public const float TwoPi = MathF.PI * 2f;

    public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;

    public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;

    public static float DbToGain(float db) => MathF.Pow(10f, db / 20f);

    public static float GainToDb(float gain) => gain <= 1e-9f ? -120f : 20f * MathF.Log10(gain);

    /// <summary>One-pole smoothing coefficient for a time constant in seconds.</summary>
    public static float Smooth(float seconds, float sampleRate) =>
        1f - MathF.Exp(-1f / MathF.Max(1f, seconds * sampleRate));

    /// <summary>Fast, bounded tanh approximation; used in feedback loops.</summary>
    public static float SoftClip(float x)
    {
        if (x <= -3f) return -1f;
        if (x >= 3f) return 1f;
        float x2 = x * x;
        return x * (27f + x2) / (27f + 9f * x2);
    }

    public static float NextDenormal(float value) => float.IsSubnormal(value) ? 0f : value;
}
