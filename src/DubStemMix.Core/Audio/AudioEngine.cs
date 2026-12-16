using System.Diagnostics;
using DubStemMix.Core.Dsp;
using DubStemMix.Core.Models;
using NAudio.Wave;

namespace DubStemMix.Core.Audio;

/// <summary>
/// The real-time mixer. It implements <see cref="ISampleProvider"/> so NAudio's WASAPI output can pull it.
/// The audio thread only reads an immutable snapshot and the loaded stems: no allocation, no lock and no
/// disk access in <see cref="Read"/>.
/// </summary>
public sealed class AudioEngine : ISampleProvider, IDisposable
{
    public const int MaxBlockFrames = 8192;
    private const int StripCount = MixState.StripCount;
    private const float TransportFadeSeconds = 0.008f;
    private const float PanicFadeSeconds = 0.060f;
    private static readonly double[] DelayDivisions = [0.25, 0.5, 0.75, 1.0, 1.5, 2.0];

    private readonly object _lifecycle = new();
    private StemTrack?[] _tracks = new StemTrack?[StripCount];
    private MixSnapshot _snapshot = MixSnapshot.Default;
    private long _songFrames;
    private long _playhead;
    private volatile bool _playing;
    private volatile int _sirenGate;
    private volatile int _sirenRise;
    private volatile int _syndrumRoll;
    private int _syndrumHit;
    private int _clearEffects;
    private volatile int _delayHold;
    private volatile int _delayDouble;
    private volatile int _tapeStop;
    private volatile int _fxOnly;
    private bool _lastSirenGate;
    private bool _lastSirenRise;
    private bool _lastSyndrumRoll;
    private int _transportVersion;
    private int _audioVersion;
    private readonly int _transportFadeSamples;
    private readonly int _panicFadeSamples;
    private readonly float _fadeStep;
    private readonly float _busRecoverStep;

    private readonly DubDelay _delay = new();
    private readonly PlateReverb _plate = new();
    private readonly PlateReverb _spring = new();
    private readonly Phaser _phaser = new();
    private readonly Flanger _flanger = new();
    private readonly MasterChain _masterChain = new();
    private readonly Siren _siren = new();
    private readonly Syndrum _syndrum = new();

    private readonly float[][] _busInL = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[][] _busInR = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[][] _busOutL = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[][] _busOutR = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[][] _busPrevL = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[][] _busPrevR = [new float[MaxBlockFrames], new float[MaxBlockFrames], new float[MaxBlockFrames]];
    private readonly float[] _dryL = new float[MaxBlockFrames];
    private readonly float[] _dryR = new float[MaxBlockFrames];
    private readonly float[] _stripL = new float[MaxBlockFrames];
    private readonly float[] _stripR = new float[MaxBlockFrames];
    private readonly float[] _masterL = new float[MaxBlockFrames];
    private readonly float[] _masterR = new float[MaxBlockFrames];
    private readonly float[] _envGain = new float[MaxBlockFrames];

    private readonly float[] _stripPeak = new float[StripCount];
    private readonly float[] _stripPrePeak = new float[StripCount];
    private readonly float[] _busPeak = new float[3];
    private double _cpuLoad;

    // Audio-thread transport state. UI threads only write _playing, _playhead and _transportVersion.
    private float _env;
    private bool _audioRendering;
    private bool _bridgeActive;
    private int _bridgePos;
    private float _bridgeHeldL;
    private float _bridgeHeldR;
    private float _lastOutL;
    private float _lastOutR;
    private int _panicFadeRemaining;
    private int _panicFadeTotal;
    private bool _panicResetPending;
    private float _busReturnGain = 1f;
    private float _busInputGain = 1f;
    private bool _reverbSpring;

    public AudioEngine(int sampleRate = 48000)
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        _transportFadeSamples = Math.Max(1, (int)MathF.Round(TransportFadeSeconds * sampleRate));
        _panicFadeSamples = Math.Max(1, (int)MathF.Round(PanicFadeSeconds * sampleRate));
        _fadeStep = 1f / _transportFadeSamples;
        _busRecoverStep = 1f / _transportFadeSamples;
        _delay.Prepare(sampleRate);
        _plate.Prepare(sampleRate, false);
        _spring.Prepare(sampleRate, true);
        _phaser.Prepare(sampleRate);
        _flanger.Prepare(sampleRate);
        _masterChain.Prepare(sampleRate);
        _siren.Prepare(sampleRate);
        _syndrum.Prepare(sampleRate);
    }

    public WaveFormat WaveFormat { get; }
    public int SampleRate => WaveFormat.SampleRate;
    public bool IsPlaying => _playing;
    public double Position => Interlocked.Read(ref _playhead) / (double)SampleRate;
    public double Duration => Interlocked.Read(ref _songFrames) / (double)SampleRate;
    public long PlayheadFrame => Interlocked.Read(ref _playhead);
    public double CpuLoad => _cpuLoad;
    public bool HasTracks => Volatile.Read(ref _tracks).Any(track => track is not null);
    public float MasterPeakL => _masterChain.PeakL;
    public float MasterPeakR => _masterChain.PeakR;
    public float GainReductionDb => _masterChain.GainReductionDb;
    public float MaxPeakDb => _masterChain.MaxPeakDb;
    public float[] StripPeaks => _stripPeak;
    public float[] StripPrePeaks => _stripPrePeak;
    public float[] BusPeaks => _busPeak;

    public event Action? PlaybackEnded;
    public event Action<float[], float[], int>? MasterAudio;

    public MixSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public void SetSnapshot(MixSnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);

    public void SetTrack(StemTrack? track, int strip)
    {
        if (strip is < 0 or >= StripCount) return;
        lock (_lifecycle)
        {
            StemTrack?[] copy = (StemTrack?[])Volatile.Read(ref _tracks).Clone();
            copy[strip] = track;
            Volatile.Write(ref _tracks, copy);
            RecalculateTimeline();
        }
    }

    public void SetTracks(IEnumerable<StemTrack> tracks)
    {
        lock (_lifecycle)
        {
            var copy = new StemTrack?[StripCount];
            foreach (StemTrack track in tracks)
            {
                if (track.Strip is >= 0 and < StripCount)
                {
                    copy[track.Strip] = track;
                }
            }

            Volatile.Write(ref _tracks, copy);
            RecalculateTimeline();
        }
    }

    public IReadOnlyList<StemTrack> Tracks => Volatile.Read(ref _tracks).Where(t => t is not null).Cast<StemTrack>().ToArray();

    public void ClearTracks()
    {
        lock (_lifecycle)
        {
            Volatile.Write(ref _tracks, new StemTrack?[StripCount]);
            RecalculateTimeline();
        }
    }

    private void RecalculateTimeline()
    {
        StemTrack?[] tracks = Volatile.Read(ref _tracks);
        long frames = tracks.Where(t => t is not null).Select(t => (long)t!.Frames).DefaultIfEmpty(0).Max();
        Interlocked.Exchange(ref _songFrames, frames);
        Interlocked.Exchange(ref _playhead, 0);
        _playing = false;
        Interlocked.Increment(ref _transportVersion);
    }

    public void Play()
    {
        if (!HasTracks) return;
        long songFrames = Interlocked.Read(ref _songFrames);
        if (songFrames <= 0) return;
        if (Interlocked.Read(ref _playhead) >= songFrames)
        {
            Interlocked.Exchange(ref _playhead, 0);
            Interlocked.Increment(ref _transportVersion);
        }

        _playing = true;
    }

    public void Pause() => _playing = false;

    public void Stop()
    {
        _playing = false;
        Interlocked.Exchange(ref _playhead, 0);
        Interlocked.Increment(ref _transportVersion);
    }

    public void Seek(double seconds)
    {
        long songFrames = Interlocked.Read(ref _songFrames);
        long frames = (long)Math.Clamp(seconds * SampleRate, 0, Math.Max(0, songFrames));
        Interlocked.Exchange(ref _playhead, frames);
        Interlocked.Increment(ref _transportVersion);
    }

    public void TriggerSiren(bool on, bool rise = false)
    {
        _sirenGate = on ? 1 : 0;
        _sirenRise = rise ? 1 : 0;
    }

    public void SetSyndrumRoll(bool on) => _syndrumRoll = on ? 1 : 0;

    /// <summary>The gestures played while the effect strips' buttons are held.</summary>
    public void SetEffectGestures(bool hold, bool doubled, bool tapeStop, bool fxOnly)
    {
        _delayHold = hold ? 1 : 0;
        _delayDouble = doubled ? 1 : 0;
        _tapeStop = tapeStop ? 1 : 0;
        _fxOnly = fxOnly ? 1 : 0;
    }

    public void TriggerSyndrum() => Interlocked.Exchange(ref _syndrumHit, 1);

    /// <summary>PANIC: fade the effect returns over 60 ms, then drop the tails and reset the effects.</summary>
    public void ClearEffects()
    {
        _sirenGate = 0;
        _sirenRise = 0;
        _syndrumRoll = 0;
        _delayHold = 0;
        _delayDouble = 0;
        _tapeStop = 0;
        _fxOnly = 0;
        Interlocked.Exchange(ref _clearEffects, 1);
    }

    public void ResetMeters()
    {
        Array.Clear(_stripPeak);
        Array.Clear(_stripPrePeak);
        Array.Clear(_busPeak);
        _masterChain.ResetMeters();
    }

    public void ResetGainReduction() => _masterChain.ResetGainReduction();

    public int Read(float[] buffer, int offset, int count)
    {
        int frames = count / 2;
        if (frames <= 0) return 0;

        int done = 0;
        while (done < frames)
        {
            int chunk = Math.Min(frames - done, MaxBlockFrames);
            long started = Stopwatch.GetTimestamp();
            ProcessChunk(buffer, offset + done * 2, chunk);
            double expected = chunk / (double)SampleRate;
            double elapsed = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            _cpuLoad = _cpuLoad * 0.92 + (elapsed / Math.Max(1e-9, expected)) * 0.08;
            done += chunk;
        }

        return frames * 2;
    }

    private void ProcessChunk(float[] output, int outputOffset, int frames)
    {
        Array.Clear(_masterL, 0, frames);
        Array.Clear(_masterR, 0, frames);

        int version = Volatile.Read(ref _transportVersion);
        bool transportReset = version != _audioVersion;
        if (transportReset)
        {
            _audioVersion = version;
            ResetDspState();
            _bridgeActive = true;
            _bridgePos = 0;
            _bridgeHeldL = _lastOutL;
            _bridgeHeldR = _lastOutR;
            _audioRendering = false;
            _env = 0f;
            _panicFadeRemaining = 0;
            _panicFadeTotal = 0;
            _panicResetPending = false;
            _busReturnGain = 1f;
            _busInputGain = 1f;
        }

        bool clearEffects = Interlocked.Exchange(ref _clearEffects, 0) == 1;
        MixSnapshot snapshot = Volatile.Read(ref _snapshot);
        long songFrames = Interlocked.Read(ref _songFrames);
        long startPlayhead = Interlocked.Read(ref _playhead);
        bool playRequested = _playing && songFrames > 0;

        if (clearEffects)
        {
            if (!transportReset && _audioRendering)
            {
                if (_panicFadeRemaining <= 0 && !_panicResetPending)
                {
                    _panicFadeTotal = _panicFadeSamples;
                    _panicFadeRemaining = _panicFadeSamples;
                    _panicResetPending = true;
                }
            }
            else
            {
                ResetEffectBuses();
                _panicFadeRemaining = 0;
                _panicResetPending = false;
                _busReturnGain = 1f;
                _busInputGain = 1f;
            }
        }

        if (playRequested)
        {
            if (transportReset)
            {
                _env = 0f;
                _audioRendering = true;
            }
            else if (!_audioRendering)
            {
                _audioRendering = true;
            }
        }
        else if (!_audioRendering && _panicResetPending)
        {
            // Silent transport: dropping the tails now is inaudible.
            ResetEffectBuses();
            _panicFadeRemaining = 0;
            _panicResetPending = false;
            _busReturnGain = 1f;
            _busInputGain = 1f;
        }

        int dest = 0;
        long sourcePosition = startPlayhead;
        bool endReached = false;

        if (_audioRendering)
        {
            StemTrack?[] tracks = Volatile.Read(ref _tracks);
            bool anySolo = false;
            for (int i = 0; i < StripCount; i++)
            {
                if (snapshot.Strips[i].Solo)
                {
                    anySolo = true;
                    break;
                }
            }

            ApplyEffectParameters(snapshot);

            while (dest < frames && _audioRendering)
            {
                if (_panicResetPending && _panicFadeRemaining <= 0)
                {
                    ResetEffectBuses();
                    _busReturnGain = 0f;
                    _busInputGain = 0f;
                    _panicResetPending = false;
                }

                if (!playRequested && _env <= 0f)
                {
                    _audioRendering = false;
                    break;
                }

                long framesToSongEnd = songFrames - sourcePosition;
                if (framesToSongEnd <= 0)
                {
                    if (snapshot.Loop)
                    {
                        sourcePosition = 0;
                        framesToSongEnd = songFrames;
                    }
                    else
                    {
                        _audioRendering = false;
                        _playing = false;
                        _env = 0f;
                        endReached = true;
                        break;
                    }
                }

                int segLen = (int)Math.Min(frames - dest, framesToSongEnd);
                if (!playRequested)
                {
                    int fadeFrames = Math.Max(1, (int)MathF.Ceiling(_env * _transportFadeSamples - 1e-4f));
                    segLen = Math.Min(segLen, fadeFrames);
                }

                if (_panicFadeRemaining > 0)
                {
                    segLen = Math.Min(segLen, _panicFadeRemaining);
                }

                if (segLen <= 0)
                {
                    break;
                }

                RenderSegment(snapshot, tracks, anySolo, sourcePosition, segLen, dest, playRequested, songFrames);
                sourcePosition += segLen;
                dest += segLen;

                if (sourcePosition >= songFrames)
                {
                    if (snapshot.Loop)
                    {
                        sourcePosition = 0;
                    }
                    else
                    {
                        _audioRendering = false;
                        _playing = false;
                        _env = 0f;
                        endReached = true;
                    }
                }
            }
        }

        if (dest < frames)
        {
            FillSilenceWithBridge(dest, frames);
            DecayMeters(frames - dest);
        }

        long newPlayhead = endReached ? songFrames : sourcePosition;
        if (newPlayhead != startPlayhead)
        {
            // A Stop or Seek from the UI (or from the MasterAudio callback) wins over this block.
            Interlocked.CompareExchange(ref _playhead, newPlayhead, startPlayhead);
        }

        for (int n = 0; n < frames; n++)
        {
            output[outputOffset + n * 2] = _masterL[n];
            output[outputOffset + n * 2 + 1] = _masterR[n];
        }

        MasterAudio?.Invoke(_masterL, _masterR, frames);

        if (endReached)
        {
            PlaybackEnded?.Invoke();
        }

        _cpuLoad = Math.Clamp(_cpuLoad, 0, 4);
    }

    private void RenderSegment(MixSnapshot snapshot, StemTrack?[] tracks, bool anySolo, long sourcePosition,
        int segLen, int dest, bool playRequested, long songFrames)
    {
        Array.Clear(_dryL, 0, segLen);
        Array.Clear(_dryR, 0, segLen);
        for (int bus = 0; bus < 3; bus++)
        {
            Array.Clear(_busInL[bus], 0, segLen);
            Array.Clear(_busInR[bus], 0, segLen);
        }

        for (int i = 0; i < StripCount; i++)
        {
            StripSnapshot strip = snapshot.Strips[i];
            StemTrack? track = tracks[i];
            float faderGain = MathF.Pow(strip.Fader, 2.5f);
            bool audible = !strip.Mute && (!anySolo || strip.Solo);
            float prePeak = 0;
            float postPeak = 0;

            if (track is not null)
            {
                int available = (int)Math.Clamp(sourcePosition, 0, track.Frames);
                int count = (int)Math.Min(segLen, Math.Max(0, track.Frames - sourcePosition));
                short[] data = track.Data;
                long baseIndex = (long)available * 2;
                if (count > 0)
                {
                    for (int n = 0; n < count; n++)
                    {
                        float l = data[baseIndex + n * 2] / 32768f;
                        float r = data[baseIndex + n * 2 + 1] / 32768f;
                        _stripL[n] = l * faderGain;
                        _stripR[n] = r * faderGain;
                        float peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                        if (peak > prePeak) prePeak = peak;
                    }
                }

                for (int n = count; n < segLen; n++)
                {
                    _stripL[n] = _stripR[n] = 0;
                }

                if (audible)
                {
                    for (int n = 0; n < segLen; n++)
                    {
                        float l = _stripL[n];
                        float r = _stripR[n];
                        _dryL[n] += l;
                        _dryR[n] += r;
                        _busInL[0][n] += l * strip.SendDelay;
                        _busInR[0][n] += r * strip.SendDelay;
                        _busInL[1][n] += l * strip.SendReverb;
                        _busInR[1][n] += r * strip.SendReverb;
                        _busInL[2][n] += l * strip.SendBus3;
                        _busInR[2][n] += r * strip.SendBus3;
                        float peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                        if (peak > postPeak) postPeak = peak;
                    }
                }

                if (strip.Throw && count > 0)
                {
                    for (int n = 0; n < count; n++)
                    {
                        // The throw taps the strip before mute and fader: a cut channel can still be thrown.
                        _busInL[0][n] += data[baseIndex + n * 2] / 32768f;
                        _busInR[0][n] += data[baseIndex + n * 2 + 1] / 32768f;
                    }
                }
            }
            else if (i is 4 or 5)
            {
                GenerateInstrument(i, snapshot, segLen, faderGain, audible, out prePeak, out postPeak);
            }
            else
            {
                Array.Clear(_stripL, 0, segLen);
                Array.Clear(_stripR, 0, segLen);
            }

            _stripPeak[i] = MathF.Max(_stripPeak[i] * 0.84f, postPeak);
            _stripPrePeak[i] = MathF.Max(_stripPrePeak[i] * 0.84f, prePeak);
        }

        // Fade the source (and therefore everything it feeds) so a fresh or reset DSP chain starts
        // from silence instead of from the first non-zero sample of its delay lines.
        for (int n = 0; n < segLen; n++)
        {
            float gain;
            if (playRequested)
            {
                gain = _env;
                if (_env < 1f) _env = MathF.Min(1f, _env + _fadeStep);
            }
            else
            {
                gain = _env;
                _env = MathF.Max(0f, _env - _fadeStep);
            }

            _envGain[n] = gain;
            if (gain != 1f)
            {
                _dryL[n] *= gain;
                _dryR[n] *= gain;
            }

            float busFade = gain;
            if (_busInputGain < 1f)
            {
                _busInputGain = MathF.Min(1f, _busInputGain + _busRecoverStep);
                busFade *= _busInputGain;
            }

            if (busFade != 1f)
            {
                for (int bus = 0; bus < 3; bus++)
                {
                    _busInL[bus][n] *= busFade;
                    _busInR[bus][n] *= busFade;
                }
            }
        }

        ProcessBuses(snapshot, segLen);

        bool fxOnly = _fxOnly != 0;
        for (int n = 0; n < segLen; n++)
        {
            float wetL = 0;
            float wetR = 0;
            for (int bus = 0; bus < 3; bus++)
            {
                float ret = snapshot.Buses[bus].Return;
                if (ret <= 0) continue;
                wetL += _busOutL[bus][n] * ret;
                wetR += _busOutR[bus][n] * ret;
            }

            float busGain = NextBusReturnGain();
            int index = dest + n;
            if (fxOnly)
            {
                _masterL[index] = wetL * busGain;
                _masterR[index] = wetR * busGain;
            }
            else
            {
                _masterL[index] = _dryL[n] + wetL * busGain;
                _masterR[index] = _dryR[n] + wetR * busGain;
            }
        }

        _masterChain.SetParameters(
            snapshot.FxValue(FXParameter.masterHighPass),
            snapshot.FxValue(FXParameter.killBass),
            snapshot.FxValue(FXParameter.killMid),
            snapshot.FxValue(FXParameter.killTop),
            snapshot.FxValue(FXParameter.dubplate),
            snapshot.FxValue(FXParameter.crackle),
            snapshot.LimiterOn);
        _masterChain.ProcessBlock(_masterL, _masterR, dest, segLen, MathF.Pow(snapshot.MasterFader, 2.5f));

        bool loop = snapshot.Loop;
        long endFadeStart = songFrames - _transportFadeSamples;
        for (int n = 0; n < segLen; n++)
        {
            int index = dest + n;
            float l = _masterL[index];
            float r = _masterR[index];

            float envGain = _envGain[n];
            if (envGain != 1f)
            {
                l *= envGain;
                r *= envGain;
            }

            if (!loop)
            {
                long position = sourcePosition + n;
                if (position >= endFadeStart)
                {
                    float t = Math.Clamp((position - endFadeStart) / (float)_transportFadeSamples, 0f, 1f);
                    float endGain = 1f - t * t * (3f - 2f * t);
                    l *= endGain;
                    r *= endGain;
                }
            }

            if (_bridgeActive)
            {
                _bridgePos++;
                float t = Math.Clamp(_bridgePos / (float)_transportFadeSamples, 0f, 1f);
                float s = t * t * (3f - 2f * t);
                l = l * s + _bridgeHeldL * (1f - s);
                r = r * s + _bridgeHeldR * (1f - s);
                if (_bridgePos >= _transportFadeSamples) _bridgeActive = false;
            }

            _lastOutL = l;
            _lastOutR = r;
            _masterL[index] = l;
            _masterR[index] = r;
        }
    }

    private void FillSilenceWithBridge(int startFrame, int endFrame)
    {
        if (!_bridgeActive)
        {
            _lastOutL = 0f;
            _lastOutR = 0f;
            return;
        }

        for (int n = startFrame; n < endFrame; n++)
        {
            float l = 0f;
            float r = 0f;
            if (_bridgeActive)
            {
                _bridgePos++;
                float t = Math.Clamp(_bridgePos / (float)_transportFadeSamples, 0f, 1f);
                float s = t * t * (3f - 2f * t);
                l = _bridgeHeldL * (1f - s);
                r = _bridgeHeldR * (1f - s);
                if (_bridgePos >= _transportFadeSamples) _bridgeActive = false;
            }

            _lastOutL = l;
            _lastOutR = r;
            _masterL[n] = l;
            _masterR[n] = r;
        }
    }

    private float NextBusReturnGain()
    {
        if (_panicFadeRemaining > 0)
        {
            float ratio = _panicFadeRemaining / (float)_panicFadeTotal;
            _panicFadeRemaining--;
            return ratio * ratio;
        }

        if (_busReturnGain < 1f)
        {
            _busReturnGain = MathF.Min(1f, _busReturnGain + _busRecoverStep);
            return _busReturnGain;
        }

        return 1f;
    }

    private void ResetEffectBuses()
    {
        _delay.Reset();
        _plate.Reset();
        _spring.Reset();
        _phaser.Reset();
        _flanger.Reset();
        for (int bus = 0; bus < 3; bus++)
        {
            Array.Clear(_busPrevL[bus]);
            Array.Clear(_busPrevR[bus]);
        }
    }

    private void ResetDspState()
    {
        ResetEffectBuses();
        _busInputGain = 1f;
        _masterChain.Reset();
        _siren.Reset();
        _syndrum.Reset();
        _lastSirenGate = false;
        _lastSirenRise = false;
        _lastSyndrumRoll = false;
    }

    private void DecayMeters(int frames)
    {
        if (frames <= 0) return;
        float decay = MathF.Pow(0.84f, frames / 128f);
        for (int i = 0; i < StripCount; i++)
        {
            _stripPeak[i] *= decay;
            _stripPrePeak[i] *= decay;
        }

        for (int i = 0; i < 3; i++) _busPeak[i] *= decay;
        _masterChain.DecayPeaks(frames);
    }

    private void GenerateInstrument(int strip, MixSnapshot snapshot, int frames, float faderGain, bool audible,
        out float prePeak, out float postPeak)
    {
        prePeak = postPeak = 0;
        bool siren = strip == 4;
        if (siren)
        {
            bool gate = _sirenGate != 0;
            bool rise = _sirenRise != 0;
            if (gate != _lastSirenGate || rise != _lastSirenRise)
            {
                _siren.Trigger(gate, rise);
                _lastSirenGate = gate;
                _lastSirenRise = rise;
            }

            _siren.SetParameters(snapshot.FxValue(FXParameter.sirenPitch),
                snapshot.FxValue(FXParameter.sirenRate), snapshot.FxValue(FXParameter.sirenWave));
        }
        else
        {
            bool roll = _syndrumRoll != 0;
            if (roll != _lastSyndrumRoll)
            {
                _syndrum.SetRoll(roll);
                _lastSyndrumRoll = roll;
            }

            if (Interlocked.Exchange(ref _syndrumHit, 0) == 1)
            {
                _syndrum.Trigger();
            }

            _syndrum.SetParameters(snapshot.FxValue(FXParameter.syndrumPitch),
                snapshot.FxValue(FXParameter.syndrumDecay), snapshot.FxValue(FXParameter.syndrumRoll),
                snapshot.Bpm);
        }

        for (int n = 0; n < frames; n++)
        {
            if (siren) _siren.Process(out _stripL[n], out _stripR[n]);
            else _syndrum.Process(out _stripL[n], out _stripR[n]);

            float raw = MathF.Max(MathF.Abs(_stripL[n]), MathF.Abs(_stripR[n]));
            if (raw > prePeak) prePeak = raw;
            _stripL[n] *= faderGain;
            _stripR[n] *= faderGain;
        }

        if (!audible) return;

        float sDelay = siren
            ? snapshot.FxValue(FXParameter.sirenDelay)
            : snapshot.FxValue(FXParameter.syndrumDelay);
        float sReverb = siren
            ? snapshot.FxValue(FXParameter.sirenReverb)
            : snapshot.FxValue(FXParameter.syndrumReverb);
        float sBus3 = siren
            ? snapshot.FxValue(FXParameter.sirenBus3)
            : snapshot.FxValue(FXParameter.syndrumBus3);

        for (int n = 0; n < frames; n++)
        {
            float l = _stripL[n];
            float r = _stripR[n];
            _dryL[n] += l;
            _dryR[n] += r;
            _busInL[0][n] += l * sDelay;
            _busInR[0][n] += r * sDelay;
            _busInL[1][n] += l * sReverb;
            _busInR[1][n] += r * sReverb;
            _busInL[2][n] += l * sBus3;
            _busInR[2][n] += r * sBus3;
            float peak = MathF.Max(MathF.Abs(l), MathF.Abs(r));
            if (peak > postPeak) postPeak = peak;
        }
    }

    private void ApplyEffectParameters(MixSnapshot snapshot)
    {
        double timeNorm = snapshot.FxValue(FXParameter.delayTime);
        if (snapshot.DelaySync)
        {
            int index = Math.Clamp((int)(timeNorm * DelayDivisions.Length), 0, DelayDivisions.Length - 1);
            double seconds = 60.0 / Math.Clamp(snapshot.Bpm, 30, 300) * DelayDivisions[index];
            timeNorm = Math.Log(Math.Clamp(seconds, 0.04, 1.5) / 0.04) / Math.Log(1.5 / 0.04);
        }

        _delay.SetParameters(timeNorm,
            snapshot.FxValue(FXParameter.delayFeedback),
            snapshot.FxValue(FXParameter.delayWow),
            snapshot.FxValue(FXParameter.delayLowCut),
            snapshot.FxValue(FXParameter.delayHighCut),
            (int)FXParameter.delayHeads.Value(snapshot.FxValue(FXParameter.delayHeads)),
            snapshot.FxValue(FXParameter.delayPingPong),
            _delayHold != 0,
            _delayDouble != 0,
            _tapeStop != 0);

        bool spring = snapshot.Buses[1].Model.Equals("spring", StringComparison.OrdinalIgnoreCase);
        _plate.SetParameters(snapshot.FxValue(FXParameter.reverbDecay),
            snapshot.FxValue(FXParameter.reverbDamping),
            snapshot.FxValue(FXParameter.reverbPredelay),
            snapshot.FxValue(FXParameter.reverbLowCut),
            snapshot.FxValue(FXParameter.reverbTone),
            false);
        _spring.SetParameters(snapshot.FxValue(FXParameter.reverbDecay),
            snapshot.FxValue(FXParameter.reverbDamping),
            snapshot.FxValue(FXParameter.reverbPredelay),
            snapshot.FxValue(FXParameter.reverbLowCut),
            snapshot.FxValue(FXParameter.reverbTone),
            true);

        _phaser.SetParameters(snapshot.FxValue(FXParameter.phaserRate),
            snapshot.FxValue(FXParameter.phaserDepth),
            snapshot.FxValue(FXParameter.phaserFeedback),
            snapshot.FxValue(FXParameter.phaserCenter),
            snapshot.FxValue(FXParameter.phaserStereo));
        _flanger.SetParameters(snapshot.FxValue(FXParameter.phaserRate),
            snapshot.FxValue(FXParameter.phaserDepth),
            snapshot.FxValue(FXParameter.phaserFeedback));

        _reverbSpring = spring;
    }

    private void ProcessBuses(MixSnapshot snapshot, int frames)
    {
        for (int bus = 0; bus < 3; bus++)
        {
            BusSnapshot source = snapshot.Buses[bus];
            if (source.SendTo is { } target && source.SendAmount > 0 && target != source.Bus)
            {
                int t = (int)target;
                for (int n = 0; n < frames; n++)
                {
                    _busInL[t][n] += _busPrevL[bus][n] * source.SendAmount;
                    _busInR[t][n] += _busPrevR[bus][n] * source.SendAmount;
                }
            }
        }

        for (int bus = 0; bus < 3; bus++)
        {
            BusSnapshot state = snapshot.Buses[bus];
            for (int n = 0; n < frames; n++)
            {
                _busOutL[bus][n] = _busOutR[bus][n] = 0;
            }

            switch (bus)
            {
                case 0:
                    for (int n = 0; n < frames; n++)
                    {
                        _delay.Process(_busInL[0][n], _busInR[0][n], out _busOutL[0][n], out _busOutR[0][n]);
                    }

                    break;
                case 1:
                    {
                        PlateReverb reverb = _reverbSpring ? _spring : _plate;
                        for (int n = 0; n < frames; n++)
                        {
                            reverb.Process(_busInL[1][n], _busInR[1][n], out _busOutL[1][n], out _busOutR[1][n]);
                        }

                        break;
                    }
                case 2:
                    if (state.Model.Equals("flanger", StringComparison.OrdinalIgnoreCase))
                    {
                        for (int n = 0; n < frames; n++)
                        {
                            _flanger.Process(_busInL[2][n], _busInR[2][n], out _busOutL[2][n], out _busOutR[2][n]);
                        }
                    }
                    else
                    {
                        for (int n = 0; n < frames; n++)
                        {
                            _phaser.Process(_busInL[2][n], _busInR[2][n], out _busOutL[2][n], out _busOutR[2][n]);
                        }
                    }

                    break;
            }

            float peak = 0;
            for (int n = 0; n < frames; n++)
            {
                peak = MathF.Max(peak, MathF.Abs(_busOutL[bus][n]));
                peak = MathF.Max(peak, MathF.Abs(_busOutR[bus][n]));
            }

            _busPeak[bus] = MathF.Max(_busPeak[bus] * 0.84f, peak);
            Array.Copy(_busOutL[bus], _busPrevL[bus], frames);
            Array.Copy(_busOutR[bus], _busPrevR[bus], frames);
        }
    }

    public void Dispose()
    {
        _playing = false;
    }
}
