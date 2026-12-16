using System.Diagnostics;
using System.Security.Cryptography;
using DubStemMix.Core.Separation;

namespace DubStemMix.Core.Tests;

public class SeparationTests
{
    [Fact]
    public void Chunk_counts_match_the_spec()
    {
        int n = OverlapAdd.ModelFrames;
        Assert.Equal(1, OverlapAdd.ChunkCount(44_100));
        Assert.Equal(2, OverlapAdd.ChunkCount(n));
        Assert.Equal(1, OverlapAdd.ChunkCount(OverlapAdd.Stride));
        Assert.Equal(2, OverlapAdd.ChunkCount(OverlapAdd.Stride + 1));
        Assert.Equal(35, OverlapAdd.ChunkCount(8_772_480));
    }

    [Fact]
    public void Window_is_positive_and_covers_every_sample()
    {
        float[] window = OverlapAdd.BuildWindow();
        Assert.Equal(OverlapAdd.ModelFrames, window.Length);
        Assert.True(window[0] > 0 && window[0] < 0.001f);
        Assert.Equal(1f, window[OverlapAdd.Overlap]);
        Assert.Equal(window[0], window[^1]);

        long total = OverlapAdd.Stride * 3L + 7;
        var accumulator = new StemAccumulator(total);
        var ones = new float[OverlapAdd.ModelFrames];
        Array.Fill(ones, 1f);
        int chunks = OverlapAdd.ChunkCount(total);
        for (int chunk = 0; chunk < chunks; chunk++)
        {
            int start = OverlapAdd.ChunkStart(chunk);
            int length = OverlapAdd.ChunkLength(total, chunk);
            accumulator.Add(ones, ones, start, length);
        }

        StereoAudio output = accumulator.TakeAudio(AudioDecoder.ModelSampleRate);
        Assert.All(output.Left, sample => Assert.InRange(sample, 0.9999f, 1.0001f));
        Assert.All(output.Right, sample => Assert.InRange(sample, 0.9999f, 1.0001f));
    }

    [Fact]
    public void Overlap_add_with_identity_chunks_returns_the_signal()
    {
        int total = OverlapAdd.Stride * 2 + 1234;
        var signal = new float[total];
        for (int i = 0; i < total; i++)
        {
            signal[i] = MathF.Sin(i * 0.01f) + 0.5f;
        }

        var accumulator = new StemAccumulator(total);
        int chunks = OverlapAdd.ChunkCount(total);
        for (int chunk = 0; chunk < chunks; chunk++)
        {
            int start = OverlapAdd.ChunkStart(chunk);
            int length = OverlapAdd.ChunkLength(total, chunk);
            var padded = new float[OverlapAdd.ModelFrames];
            Array.Copy(signal, start, padded, 0, length);
            accumulator.Add(padded, padded, start, length);
        }

        StereoAudio output = accumulator.TakeAudio(AudioDecoder.ModelSampleRate);
        for (int i = 0; i < total; i += 97)
        {
            Assert.True(MathF.Abs(signal[i] - output.Left[i]) < 1e-4f, $"left sample {i}");
            Assert.True(MathF.Abs(signal[i] - output.Right[i]) < 1e-4f, $"right sample {i}");
        }
    }

    [Fact]
    public void Bag_rows_are_the_networks_own_speciality()
    {
        int n = OverlapAdd.ModelFrames;
        var tensor = new float[4 * 2 * n];
        for (int row = 0; row < 4; row++)
        {
            for (int channel = 0; channel < 2; channel++)
            {
                tensor[(row * 2 + channel) * n] = row * 10 + channel;
            }
        }

        foreach (StemKind stem in StemKinds.All)
        {
            (ReadOnlyMemory<float> left, ReadOnlyMemory<float> right) = BagOutput.Row(tensor, stem);
            Assert.Equal(stem.Row() * 10, left.Span[0]);
            Assert.Equal(stem.Row() * 10 + 1, right.Span[0]);
        }

        Assert.Equal(0, StemKind.Drums.Row());
        Assert.Equal(1, StemKind.Bass.Row());
        Assert.Equal(2, StemKind.Other.Row());
        Assert.Equal(3, StemKind.Vocals.Row());
        Assert.Equal("other.wav", StemKind.Other.FileName());
        Assert.True(StemKinds.TryParse("vocals", out StemKind parsed));
        Assert.Equal(StemKind.Vocals, parsed);
    }

    [Fact]
    public void Decoder_gives_stereo_44k_whatever_the_source()
    {
        using var temp = new TempDirectory();
        (int rate, int channels)[] sources = [(22_050, 1), (48_000, 2), (44_100, 2)];
        foreach ((int rate, int channels) in sources)
        {
            string path = TestAudio.Sine(temp.File($"song-{rate}.wav"), rate, channels, 2.0, 220, 0.4f);
            StereoAudio audio = AudioDecoder.Load(path);

            Assert.InRange(Math.Abs(audio.Frames - 88_200), 0, 2048);
            Assert.Equal(audio.Left.Length, audio.Right.Length);
            Assert.Equal(AudioDecoder.ModelSampleRate, audio.SampleRate);
            double energy = 0;
            for (int i = 4410; i < 8820; i++)
            {
                energy += audio.Left[i] * audio.Left[i];
            }

            energy /= 4410;
            Assert.InRange(energy, 0.06, 0.10);
            if (channels == 1)
            {
                Assert.Equal(audio.Left[5000], audio.Right[5000]);
            }
        }
    }

    [Fact]
    public void Writer_round_trips_float32_above_full_scale()
    {
        using var temp = new TempDirectory();
        string path = temp.File("out.wav");
        int frames = 10_000;
        var left = new float[frames];
        var right = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            left[i] = i / 10_000f * 1.5f;
            right[i] = -i / 10_000f;
        }

        StemWriter.Write(new StereoAudio(left, right, AudioDecoder.ModelSampleRate), path);
        StereoAudio back = AudioDecoder.Load(path);

        Assert.Equal(frames, back.Frames);
        Assert.InRange(back.Left[9999], 1.4997f, 1.4999f);
        Assert.InRange(back.Right[5000], -0.5001f, -0.4999f);
    }

    [Fact]
    public void File_hash_is_the_sha256_of_the_contents()
    {
        using var temp = new TempDirectory();
        string path = temp.File("song.wav");
        byte[] bytes = "dub version"u8.ToArray();
        File.WriteAllBytes(path, bytes);
        string expected = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        Assert.Equal(expected, FileHash.Sha256(path));
    }

    [Fact]
    public void Model_catalog_pins_four_networks()
    {
        Assert.Equal(4, ModelCatalog.Files.Count);
        Assert.Equal(StemKinds.All.OrderBy(stem => stem), ModelCatalog.Files.Select(file => file.Stem).OrderBy(stem => stem));
        Assert.All(ModelCatalog.Files, file =>
        {
            Assert.Equal(165_612_636, file.Bytes);
            Assert.Equal(64, file.Sha256.Length);
            Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
            Assert.Contains(ModelCatalog.Repository, file.Url.ToString());
            Assert.Contains(ModelCatalog.Revision, file.Url.ToString());
        });
        Assert.Equal(4 * 165_612_636L, ModelCatalog.TotalBytes);
        Assert.Equal("htdemucs_ft@8616370e", ModelCatalog.Id);
        Assert.Contains("htdemucs_ft", ModelCatalog.LicenseNotice);
        Assert.Contains("MUSDB18-HQ", ModelCatalog.LicenseNotice);
    }

    [Fact]
    public void Model_store_reports_missing_partial_ready_and_deletes()
    {
        using var temp = new TempDirectory();
        var files = new List<ModelFile>
        {
            new(StemKind.Drums, "drums.onnx", 4, new string('a', 64)),
            new(StemKind.Bass, "bass.onnx", 3, new string('b', 64)),
        };
        var store = new ModelStore(temp.File("models"), files);

        Assert.True(store.Status.IsMissing);
        Assert.False(store.IsReady);
        Directory.CreateDirectory(store.Directory);

        File.WriteAllBytes(store.PathFor(StemKind.Drums), [1, 2, 3, 4]);
        Assert.True(store.Status.IsPartial);
        Assert.Equal(1, store.Status.Ready);
        Assert.Equal(2, store.Status.Total);

        File.WriteAllBytes(store.PathFor(StemKind.Bass), [1, 2, 3]);
        Assert.True(store.IsReady);
        Assert.True(store.Status.IsReady);

        File.WriteAllBytes(store.PathFor(StemKind.Bass), [1, 2, 3, 4, 5]);
        Assert.False(store.IsReady);
        Assert.True(store.Status.IsPartial);

        store.Delete();
        Assert.False(Directory.Exists(store.Directory));
        Assert.True(store.Status.IsMissing);
    }

    [Fact]
    public void Progress_fraction_covers_four_networks()
    {
        Assert.Equal(5 / 40.0, new SeparationProgress(StemKind.Drums, 5, 10).Fraction, 6);
        Assert.Equal(0.75, new SeparationProgress(StemKind.Other, 10, 10).Fraction, 6);
        Assert.Equal(1.0, new SeparationProgress(StemKind.Vocals, 10, 10).Fraction, 6);
        Assert.Equal(0.0, new SeparationProgress(StemKind.Drums, 0, 0).Fraction, 6);
    }

    [Fact]
    public async Task Job_writes_four_stems_and_a_manifest_then_reuses_them()
    {
        using var temp = new TempDirectory();
        string root = temp.File("stems");
        string source = TestAudio.Sine(temp.File("My Song.wav"), 44_100, 2, 1.0, 220, 0.4f);
        var seen = new List<StemKind>();
        var progress = new List<SeparationProgress>();

        SeparationResult result = await SeparationJob.RunAsync(source, root,
            () => new FakeSeparator(seen), progress.Add);

        Assert.False(result.Reused);
        Assert.Equal(4, result.Stems.Count);
        Assert.StartsWith("My Song", Path.GetFileName(result.Folder));
        Assert.Equal(StemKinds.All, seen);
        Assert.NotEmpty(progress);
        Assert.Contains(progress, item => item.Stem == StemKind.Vocals);
        for (int i = 1; i < progress.Count; i++)
        {
            Assert.True(progress[i].Fraction >= progress[i - 1].Fraction);
        }

        foreach (StemKind stem in StemKinds.All)
        {
            StereoAudio audio = AudioDecoder.Load(result.Stems[stem]);
            float expected = 0.4f * (stem.Row() + 1) * 0.1f;
            float peak = audio.Left.Skip(1000).Max();
            Assert.InRange(peak, expected - 0.01f, expected + 0.01f);
        }

        Assert.True(File.Exists(Path.Combine(result.Folder, StemManifest.FileName)));
        Assert.NotNull(SeparationJob.ExistingResult(source, SeparationJob.Fingerprint(source), root));

        SeparationResult again = await SeparationJob.RunAsync(source, root,
            () => throw new InvalidOperationException("The separator must not run for cached stems"));
        Assert.True(again.Reused);
        Assert.Equal(result.Folder, again.Folder);
    }

    [Fact]
    public async Task Existing_result_rejects_a_manifest_from_another_model()
    {
        using var temp = new TempDirectory();
        string root = temp.File("stems");
        string source = TestAudio.Sine(temp.File("song.wav"), 44_100, 2, 0.5);
        SeparationResult result = await SeparationJob.RunAsync(source, root, () => new FakeSeparator([]));
        string manifestPath = Path.Combine(result.Folder, StemManifest.FileName);
        var options = DubStemMix.Core.Projects.Project.JsonOptions;
        StemManifest manifest = System.Text.Json.JsonSerializer.Deserialize<StemManifest>(
            File.ReadAllText(manifestPath), options)!;
        manifest.Model = "htdemucs_ft@00000000";
        File.WriteAllText(manifestPath, System.Text.Json.JsonSerializer.Serialize(manifest, options));

        Assert.Null(SeparationJob.ExistingResult(source, SeparationJob.Fingerprint(source), root));
    }

    [Fact]
    public async Task Cancelled_job_stops_quickly_and_leaves_nothing()
    {
        using var temp = new TempDirectory();
        string root = temp.File("stems");
        string source = TestAudio.Sine(temp.File("long.wav"), 44_100, 2, 30.0);
        using var cancellation = new CancellationTokenSource();
        Task<SeparationResult> task = SeparationJob.RunAsync(source, root,
            () => new FakeSeparator([], delayPerChunk: TimeSpan.FromMilliseconds(50)),
            cancellationToken: cancellation.Token);

        await Task.Delay(150);
        var watch = Stopwatch.StartNew();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Cancellation took {watch.Elapsed}");
        string[] leftovers = Directory.Exists(root)
            ? Directory.GetFileSystemEntries(root)
            : [];
        Assert.Empty(leftovers);
    }

    [Fact]
    public void Folder_name_is_sanitized_and_keeps_the_fingerprint()
    {
        using var temp = new TempDirectory();
        string folder = SeparationJob.FolderFor(temp.File("My: Song?.wav"),
            "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", temp.Path);

        string name = Path.GetFileName(folder);
        Assert.Equal("My- Song- [abcdef01]", name);
        Assert.Equal(temp.Path, Path.GetDirectoryName(folder));
    }

    private sealed class FakeSeparator : IStemSeparator
    {
        private readonly List<StemKind> _seen;
        private readonly TimeSpan _delayPerChunk;

        public FakeSeparator(List<StemKind> seen, TimeSpan delayPerChunk = default)
        {
            _seen = seen;
            _delayPerChunk = delayPerChunk;
        }

        public StereoAudio Separate(StemKind stem, StereoAudio mix, Action<int, int> progress,
            CancellationToken cancellationToken)
        {
            _seen.Add(stem);
            int count = OverlapAdd.ChunkCount(mix.Frames);
            for (int chunk = 0; chunk < count; chunk++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_delayPerChunk > TimeSpan.Zero)
                {
                    cancellationToken.WaitHandle.WaitOne(_delayPerChunk);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                progress(chunk + 1, count);
            }

            float gain = (stem.Row() + 1) * 0.1f;
            var left = new float[mix.Frames];
            var right = new float[mix.Frames];
            for (int i = 0; i < mix.Frames; i++)
            {
                left[i] = mix.Left[i] * gain;
                right[i] = mix.Right[i] * gain;
            }

            return new StereoAudio(left, right, mix.SampleRate);
        }
    }
}
