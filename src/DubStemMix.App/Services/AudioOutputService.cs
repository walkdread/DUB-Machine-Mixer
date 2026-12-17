using DubStemMix.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DubStemMix.App.Services;

public sealed record AudioDeviceInfo(string? DeviceName, int SampleRate, int Channels, int BitsPerSample)
{
    public static AudioDeviceInfo Fallback { get; } = new(null, 48000, 2, 32);
}

/// <summary>Chosen output endpoint and buffer size. DeviceId is "default", "wasapi:&lt;id&gt;" or "winmm:&lt;n&gt;".</summary>
public sealed record AudioOutputRequest(string? DeviceId, string DeviceName, int BufferFrames);

/// <summary>WASAPI shared-mode output (default or a chosen endpoint) with WinMM and default fallbacks.</summary>
public sealed class AudioOutputService : IDisposable
{
    private IWavePlayer? _output;
    private MMDevice? _ownedDevice;

    public string DeviceName { get; private set; } = "No audio device";
    public string Backend { get; private set; } = string.Empty;
    public int LatencyMilliseconds { get; private set; } = 100;
    public int BufferFrames { get; private set; } = AudioBufferOptions.DefaultFrames;
    public string? Error { get; private set; }
    public bool IsRunning => _output?.PlaybackState == PlaybackState.Playing;

    public static AudioDeviceInfo ProbeDefaultDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            WaveFormat format = device.AudioClient.MixFormat;
            return new AudioDeviceInfo(device.FriendlyName, format.SampleRate, format.Channels,
                format.BitsPerSample);
        }
        catch
        {
            return AudioDeviceInfo.Fallback;
        }
    }

    public void Start(AudioEngine engine, AudioDeviceInfo? fallbackDevice, AudioOutputRequest request)
    {
        Dispose();
        Error = null;
        BufferFrames = AudioBufferOptions.Normalize(request.BufferFrames);
        int wasapiLatency = AudioBufferOptions.WasapiLatencyMilliseconds(BufferFrames, engine.SampleRate);
        int waveLatency = AudioBufferOptions.WinOutLatencyMilliseconds(BufferFrames, engine.SampleRate);
        string defaultName = fallbackDevice?.DeviceName ?? "Default output";
        string requestedName = request.DeviceName ?? string.Empty;
        string? firstError = null;

        if (AudioDeviceIds.TryWinMm(request.DeviceId, AudioDeviceIds.WinMmPrefix, out int waveDevice))
        {
            WaveOutEvent? wave = null;
            try
            {
                wave = new WaveOutEvent
                {
                    DeviceNumber = waveDevice,
                    DesiredLatency = waveLatency,
                    NumberOfBuffers = 3,
                };
                wave.Init(engine);
                wave.Play();
                _output = wave;
                wave = null;
                DeviceName = requestedName.Length > 0 ? requestedName : $"WaveOut {waveDevice + 1}";
                Backend = "WinMM";
                LatencyMilliseconds = waveLatency;
                return;
            }
            catch (Exception error)
            {
                firstError = error.Message;
                DisposeQuietly(wave);
            }
        }
        else if (AudioDeviceIds.TryWasapi(request.DeviceId, AudioDeviceIds.WasapiPrefix, out string? endpointId)
                 && endpointId is not null)
        {
            MMDevice? device = null;
            WasapiOut? wasapi = null;
            try
            {
                using (var enumerator = new MMDeviceEnumerator())
                {
                    device = enumerator.GetDevice(endpointId);
                }

                WaveFormat mix = device.AudioClient.MixFormat;
                ISampleProvider source = engine;
                if (mix.SampleRate != engine.SampleRate)
                {
                    source = new WdlResamplingSampleProvider(source, mix.SampleRate);
                }

                if (mix.Channels == 1)
                {
                    source = new StereoToMonoSampleProvider(source);
                }
                else if (mix.Channels != 2)
                {
                    throw new InvalidOperationException($"Unsupported output channel count ({mix.Channels})");
                }

                IWaveProvider provider = mix.Encoding == WaveFormatEncoding.Pcm && mix.BitsPerSample == 16
                    ? source.ToWaveProvider16()
                    : source.ToWaveProvider();
                wasapi = new WasapiOut(device, AudioClientShareMode.Shared, true, wasapiLatency);
                wasapi.Init(provider);
                wasapi.Play();
                _output = wasapi;
                _ownedDevice = device;
                wasapi = null;
                device = null;
                DeviceName = requestedName.Length > 0 ? requestedName : "WASAPI output";
                Backend = "WASAPI shared";
                LatencyMilliseconds = wasapiLatency;
                return;
            }
            catch (Exception error)
            {
                firstError = error.Message;
                DisposeQuietly(wasapi);
                DisposeQuietly(device);
            }
        }

        // Default WASAPI shared output.
        WasapiOut? defaultWasapi = null;
        try
        {
            defaultWasapi = new WasapiOut(AudioClientShareMode.Shared, wasapiLatency);
            defaultWasapi.Init(engine);
            defaultWasapi.Play();
            _output = defaultWasapi;
            defaultWasapi = null;
            DeviceName = defaultName;
            Backend = "WASAPI shared";
            LatencyMilliseconds = wasapiLatency;
            Error = firstError;
            return;
        }
        catch (Exception wasapiError)
        {
            DisposeQuietly(defaultWasapi);
            firstError ??= wasapiError.Message;
        }

        // WinMM fallback on the system default device.
        WaveOutEvent? fallback = null;
        try
        {
            fallback = new WaveOutEvent { DesiredLatency = waveLatency, NumberOfBuffers = 3 };
            fallback.Init(engine);
            fallback.Play();
            _output = fallback;
            fallback = null;
            DeviceName = defaultName;
            Backend = "WinMM";
            LatencyMilliseconds = waveLatency;
            Error = firstError;
            return;
        }
        catch (Exception waveError)
        {
            DisposeQuietly(fallback);
            Error = $"{firstError} / {waveError.Message}";
            DeviceName = "No audio device";
            Backend = "off";
        }
    }

    public void Dispose()
    {
        IWavePlayer? output = _output;
        _output = null;
        if (output is not null)
        {
            try
            {
                output.Stop();
            }
            catch (Exception)
            {
                // Closing a dead device must not crash the app.
            }

            try
            {
                output.Dispose();
            }
            catch (Exception)
            {
                // Same.
            }
        }

        DisposeQuietly(_ownedDevice);
        _ownedDevice = null;
    }

    private static void DisposeQuietly(IDisposable? disposable)
    {
        if (disposable is null)
        {
            return;
        }

        try
        {
            disposable.Dispose();
        }
        catch (Exception)
        {
            // Best effort cleanup on the fallback path.
        }
    }
}
