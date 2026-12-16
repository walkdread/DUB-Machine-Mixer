using System.IO;
using System.Runtime.InteropServices;
using DubStemMix.Core.Audio;

namespace DubStemMix.App.Services;

/// <summary>
/// Records the master output to a 16-bit stereo WAV. The audio callback writes interleaved frames
/// into a preallocated ring owned by one recording session; a background thread does the file I/O.
/// No allocation, lock or disk access happens on the audio thread, and a slow disk drops frames
/// instead of stalling the mixer.
/// </summary>
public sealed class WavRecorder : IDisposable
{
    private readonly object _gate = new();
    private readonly AudioEngine _engine;
    private RecordingSession? _session;
    private long _lastDroppedFrames;
    private bool _recording;

    public WavRecorder(AudioEngine engine) => _engine = engine;

    public bool IsRecording
    {
        get
        {
            lock (_gate)
            {
                return _recording;
            }
        }
    }

    /// <summary>Frames lost because the writer could not keep up. Zero on a healthy machine.</summary>
    public long DroppedFrames
    {
        get
        {
            RecordingSession? session = Volatile.Read(ref _session);
            return session?.DroppedFrames ?? Interlocked.Read(ref _lastDroppedFrames);
        }
    }

    public string? RecordingPath { get; private set; }

    public void Start(string path)
    {
        lock (_gate)
        {
            if (_recording)
            {
                return;
            }

            var session = new RecordingSession(path, _engine.SampleRate);
            _session = session;
            _recording = true;
            RecordingPath = path;
            _engine.MasterAudio += OnMasterAudio;
        }
    }

    public string? Stop()
    {
        RecordingSession? session;
        lock (_gate)
        {
            if (!_recording)
            {
                return null;
            }

            _engine.MasterAudio -= OnMasterAudio;
            session = _session;
            _session = null;
            _recording = false;
        }

        string? path = session?.Stop();
        if (session is not null)
        {
            Interlocked.Exchange(ref _lastDroppedFrames, session.DroppedFrames);
        }

        RecordingPath = null;
        return path;
    }

    private void OnMasterAudio(float[] left, float[] right, int frames) =>
        Volatile.Read(ref _session)?.Write(left, right, frames);

    private sealed class RecordingSession : IDisposable
    {
        private const int RingSeconds = 10;
        private const int WriterChunkFrames = 2048;

        private readonly string _path;
        private readonly int _sampleRate;
        private readonly int _ringFrames;
        private readonly float[] _ring;
        private readonly FileStream _stream;
        private readonly BinaryWriter _writer;
        private readonly Thread _thread;
        private readonly short[] _samples = new short[WriterChunkFrames * 2];
        private long _writeFrames;
        private long _readFrames;
        private long _droppedFrames;
        private long _dataBytes;
        private volatile bool _running = true;

        public RecordingSession(string path, int sampleRate)
        {
            _path = path;
            _sampleRate = sampleRate;
            _ringFrames = Math.Max(sampleRate * RingSeconds, AudioEngine.MaxBlockFrames * 2);
            _ring = new float[_ringFrames * 2];

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            _stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            _writer = new BinaryWriter(_stream);
            WriteHeader(0);

            _thread = new Thread(WriteLoop)
            {
                IsBackground = true,
                Name = "DubStemMix WAV writer",
            };
            _thread.Start();
        }

        public long DroppedFrames => Interlocked.Read(ref _droppedFrames);

        /// <summary>Called on the audio thread. Must not allocate, lock or touch the disk.</summary>
        public void Write(float[] left, float[] right, int frames)
        {
            if (!_running || frames <= 0 || frames > _ringFrames)
            {
                return;
            }

            long read = Interlocked.Read(ref _readFrames);
            long write = Interlocked.Read(ref _writeFrames);
            if (write - read + frames > _ringFrames)
            {
                Interlocked.Add(ref _droppedFrames, frames);
                return;
            }

            int start = (int)(write % _ringFrames);
            int first = Math.Min(frames, _ringFrames - start);
            for (int i = 0; i < first; i++)
            {
                _ring[(start + i) * 2] = left[i];
                _ring[(start + i) * 2 + 1] = right[i];
            }

            for (int i = first; i < frames; i++)
            {
                int target = i - first;
                _ring[target * 2] = left[i];
                _ring[target * 2 + 1] = right[i];
            }

            Interlocked.Add(ref _writeFrames, frames);
        }

        public string? Stop()
        {
            _running = false;
            try
            {
                _thread.Join(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // A failed writer already stopped itself; the file is closed below.
            }

            try
            {
                _writer.Flush();
                long bytes = _dataBytes;
                _stream.Seek(0, SeekOrigin.Begin);
                WriteHeader(bytes);
                _writer.Flush();
            }
            catch
            {
                // Ignore header failures; the partial file is still closed.
            }

            Dispose();
            return _path;
        }

        public void Dispose()
        {
            try
            {
                _writer.Dispose();
            }
            catch
            {
                // Ignore close failures.
            }

            try
            {
                _stream.Dispose();
            }
            catch
            {
                // Ignore close failures.
            }

            GC.SuppressFinalize(this);
        }

        private void WriteLoop()
        {
            try
            {
                while (true)
                {
                    long read = Interlocked.Read(ref _readFrames);
                    long write = Interlocked.Read(ref _writeFrames);
                    long available = write - read;
                    if (available <= 0)
                    {
                        if (!_running)
                        {
                            break;
                        }

                        Thread.Sleep(2);
                        continue;
                    }

                    int frames = (int)Math.Min(available, WriterChunkFrames);
                    int start = (int)(read % _ringFrames);
                    int first = Math.Min(frames, _ringFrames - start);
                    WriteFrames(start, first);
                    if (first < frames)
                    {
                        WriteFrames(0, frames - first);
                    }

                    Interlocked.Add(ref _readFrames, frames);
                }
            }
            catch
            {
                _running = false;
            }
        }

        private void WriteFrames(int startFrame, int frames)
        {
            int done = 0;
            while (done < frames)
            {
                int count = Math.Min(WriterChunkFrames, frames - done);
                for (int i = 0; i < count; i++)
                {
                    int source = (startFrame + done + i) * 2;
                    _samples[i * 2] = (short)(Math.Clamp(_ring[source], -1f, 1f) * short.MaxValue);
                    _samples[i * 2 + 1] = (short)(Math.Clamp(_ring[source + 1], -1f, 1f) * short.MaxValue);
                }

                _writer.Write(MemoryMarshal.AsBytes(_samples.AsSpan(0, count * 2)));
                _dataBytes += count * 2 * sizeof(short);
                done += count;
            }
        }

        private void WriteHeader(long dataBytes)
        {
            _writer.Write("RIFF"u8.ToArray());
            _writer.Write((int)(36 + dataBytes));
            _writer.Write("WAVE"u8.ToArray());
            _writer.Write("fmt "u8.ToArray());
            _writer.Write(16);
            _writer.Write((short)1);
            _writer.Write((short)2);
            _writer.Write(_sampleRate);
            _writer.Write(_sampleRate * 2 * sizeof(short));
            _writer.Write((short)(2 * sizeof(short)));
            _writer.Write((short)16);
            _writer.Write("data"u8.ToArray());
            _writer.Write((int)dataBytes);
        }
    }

    public void Dispose() => Stop();
}
