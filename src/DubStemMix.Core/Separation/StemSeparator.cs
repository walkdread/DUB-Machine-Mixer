namespace DubStemMix.Core.Separation;

/// <summary>One network's separation of a whole song; the job calls it once per stem.</summary>
public interface IStemSeparator
{
    StereoAudio Separate(StemKind stem, StereoAudio mix, Action<int, int> progress, CancellationToken cancellationToken);
}

/// <summary>Where a separation stands: one network at a time, chunk by chunk.</summary>
public readonly record struct SeparationProgress(StemKind Stem, int Chunk, int ChunkCount)
{
    /// <summary>Over the whole job: four networks times <see cref="ChunkCount"/> chunks.</summary>
    public double Fraction
    {
        get
        {
            if (ChunkCount <= 0)
            {
                return 0;
            }

            double value = ((double)Stem.Row() * ChunkCount + Chunk) / (StemKinds.All.Count * ChunkCount);
            return Math.Clamp(value, 0, 1);
        }
    }
}

/// <summary>A network's output is [1, 4, 2, N]; only its own row is kept: each network's speciality.</summary>
public static class BagOutput
{
    public const int Channels = 2;
    public const int StemCount = 4;

    public static int ChannelOffset(StemKind stem, int channel)
    {
        if (channel is < 0 or >= Channels)
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }

        return (stem.Row() * Channels + channel) * OverlapAdd.ModelFrames;
    }

    public static (ReadOnlyMemory<float> Left, ReadOnlyMemory<float> Right) Row(
        ReadOnlyMemory<float> tensor, StemKind stem)
    {
        int required = StemCount * Channels * OverlapAdd.ModelFrames;
        if (tensor.Length < required)
        {
            throw new ArgumentException("The separation output is smaller than expected", nameof(tensor));
        }

        int left = ChannelOffset(stem, 0);
        return (tensor.Slice(left, OverlapAdd.ModelFrames),
            tensor.Slice(left + OverlapAdd.ModelFrames, OverlapAdd.ModelFrames));
    }
}
