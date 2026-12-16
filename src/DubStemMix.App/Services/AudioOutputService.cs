using DubStemMix.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DubStemMix.App.Services;

public sealed record AudioDeviceInfo(string? DeviceName, int SampleRate, int Channels, int BitsPerSample)
{
    public static AudioDeviceInfo Fallback { get; } = new(null, 48000, 2, 32);
}

/// <summary>WASAPI shared-mode output with a WinMM fallback for stubborn devices.</summary>
public sealed class AudioOutputService : IDisposable
{
    private IWavePlayer? _output;

    public string DeviceName { get; private set; } = "No audio device";
    public string Backend { get; private set; } = string.Empty;
    public int LatencyMilliseconds { get; private set; } = 100;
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

    public void Start(AudioEngine engine, string? fallbackName)
    {
        Error = null;
        WasapiOut? wasapi = null;
        try
        {
            wasapi = new WasapiOut(AudioClientShareMode.Shared, LatencyMilliseconds);
            wasapi.Init(engine);
            wasapi.Play();
            _output = wasapi;
            wasapi = null;
            DeviceName = fallbackName ?? "Default output";
            Backend = "WASAPI shared";
            LatencyMilliseconds = Math.Min(LatencyMilliseconds, 100);
            return;
        }
        catch (Exception wasapiError)
        {
            try
            {
                wasapi?.Dispose();
            }
            catch
            {
                // A failed WASAPI device must not block the fallback.
            }

            try
            {
                var wave = new WaveOutEvent { DesiredLatency = 150, NumberOfBuffers = 3 };
                wave.Init(engine);
                wave.Play();
                _output = wave;
                DeviceName = fallbackName ?? "Default output";
                Backend = "WaveOut";
                LatencyMilliseconds = 150;
                Error = wasapiError.Message;
                return;
            }
            catch (Exception waveError)
            {
                Error = $"{wasapiError.Message} / {waveError.Message}";
                DeviceName = "No audio device";
                Backend = "off";
            }
        }
    }

    public void Dispose()
    {
        if (_output is null)
        {
            return;
        }

        try
        {
            _output.Stop();
            _output.Dispose();
        }
        catch
        {
            // Closing a dead device must not crash the app.
        }
        finally
        {
            _output = null;
        }
    }
}
