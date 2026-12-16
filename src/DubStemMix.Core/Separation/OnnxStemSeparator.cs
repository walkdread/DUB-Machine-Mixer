using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DubStemMix.Core.Separation;

/// <summary>Where ONNX Runtime runs the networks. Auto prefers DirectML and falls back to the CPU.</summary>
public enum SeparationDevice
{
    Auto,
    Cpu,
    DirectMl,
}

/// <summary>
/// htdemucs_ft through ONNX Runtime: one session and one network at a time, the whole song per network,
/// every chunk zero-padded to the model's fixed 343,980 frames.
/// </summary>
public sealed class OnnxStemSeparator : IStemSeparator
{
    private const string InputName = "mix";
    private const string OutputName = "stems";

    private readonly ModelStore _store;
    private readonly SeparationDevice _device;
    private readonly int? _threads;

    public OnnxStemSeparator(ModelStore store, SeparationDevice device = SeparationDevice.Auto, int? threads = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _device = device;
        _threads = threads;
    }

    public StereoAudio Separate(StemKind stem, StereoAudio mix, Action<int, int> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mix);
        ArgumentNullException.ThrowIfNull(progress);

        if (_device == SeparationDevice.Cpu)
        {
            return SeparateWith(stem, mix, useDirectMl: false, progress, cancellationToken);
        }

        try
        {
            return SeparateWith(stem, mix, useDirectMl: true, progress, cancellationToken);
        }
        catch (Exception error) when (_device == SeparationDevice.Auto && IsProviderFailure(error))
        {
            // No compatible GPU or DirectML runtime: run the same network on the CPU.
            return SeparateWith(stem, mix, useDirectMl: false, progress, cancellationToken);
        }
    }

    private static bool IsProviderFailure(Exception error) =>
        error is not OperationCanceledException and not SeparationException and not OutOfMemoryException;

    private StereoAudio SeparateWith(StemKind stem, StereoAudio mix, bool useDirectMl,
        Action<int, int> progress, CancellationToken cancellationToken)
    {
        string modelPath = _store.PathFor(stem);
        if (!File.Exists(modelPath))
        {
            throw new SeparationException("The separation models are not downloaded");
        }

        int n = OverlapAdd.ModelFrames;
        int chunkCount = OverlapAdd.ChunkCount(mix.Frames);
        var accumulator = new StemAccumulator(mix.Frames);
        using InferenceSession session = CreateSession(modelPath, useDirectMl);
        var input = new float[2 * n];
        int[] dimensions = [1, 2, n];
        string[] outputNames = [OutputName];

        for (int chunk = 0; chunk < chunkCount; chunk++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int start = OverlapAdd.ChunkStart(chunk);
            int length = OverlapAdd.ChunkLength(mix.Frames, chunk);
            // Fill the input: the chunk, zero-padded to N.
            Array.Clear(input, 0, input.Length);
            Array.Copy(mix.Left, start, input, 0, length);
            Array.Copy(mix.Right, start, input, n, length);

            var tensor = new DenseTensor<float>(input, dimensions);
            using var results = session.Run([NamedOnnxValue.CreateFromTensor(InputName, tensor)], outputNames);
            Tensor<float>? output = null;
            foreach (DisposableNamedOnnxValue result in results)
            {
                if (result.Name == OutputName)
                {
                    output = result.AsTensor<float>();
                    break;
                }
            }

            if (output is null)
            {
                throw new SeparationException("The separation model returned no output");
            }

            ReadOnlySpan<float> values;
            if (output is DenseTensor<float> dense)
            {
                values = dense.Buffer.Span;
            }
            else
            {
                values = output.ToArray();
            }

            int expected = BagOutput.StemCount * BagOutput.Channels * n;
            if (values.Length < expected)
            {
                throw new SeparationException("The separation model returned an unexpected shape");
            }

            ReadOnlySpan<float> left = values.Slice(BagOutput.ChannelOffset(stem, 0), length);
            ReadOnlySpan<float> right = values.Slice(BagOutput.ChannelOffset(stem, 1), length);
            accumulator.Add(left, right, start, length);
            progress(chunk + 1, chunkCount);
        }

        return accumulator.TakeAudio(AudioDecoder.ModelSampleRate);
    }

    private InferenceSession CreateSession(string modelPath, bool useDirectMl)
    {
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        if (_threads is > 0)
        {
            options.IntraOpNumThreads = _threads.Value;
        }

        if (useDirectMl)
        {
            options.AppendExecutionProvider_DML(0);
        }

        return new InferenceSession(modelPath, options);
    }
}
