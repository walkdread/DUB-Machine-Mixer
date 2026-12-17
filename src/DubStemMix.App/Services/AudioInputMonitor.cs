using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DubStemMix.App.Services;

/// <summary>
/// Opens the selected input device for metering only: it reads the peak level and never feeds the
/// mixer. The audio thread writes the peak with a single exchange; the UI polls it.
/// </summary>
public sealed class AudioInputMonitor : IDisposable
{
    private IWaveIn? _capture;
    private MMDevice? _ownedDevice;
    private long _peakBits;

    public string? Error { get; private set; }
    public bool IsRunning => _capture is not null;

    public double TakePeak() => BitConverter.Int64BitsToDouble(Interlocked.Exchange(ref _peakBits, 0));

    public void Start(string? deviceId)
    {
        Stop();
        Error = null;
        try
        {
            if (AudioDeviceIds.TryWinMm(deviceId, AudioDeviceIds.WinMmInputPrefix, out int number))
            {
                var wave = new WaveInEvent
                {
                    DeviceNumber = number,
                    WaveFormat = new WaveFormat(48000, 16, 2),
                    BufferMilliseconds = 50,
                    NumberOfBuffers = 2,
                };
                StartCapture(wave);
                return;
            }

            WasapiCapture capture;
            if (AudioDeviceIds.TryWasapi(deviceId, AudioDeviceIds.WasapiInputPrefix, out string? endpointId)
                && endpointId is not null)
            {
                var enumerator = new MMDeviceEnumerator();
                try
                {
                    MMDevice device = enumerator.GetDevice(endpointId);
                    _ownedDevice = device;
                    capture = new WasapiCapture(device, true, 50);
                }
                finally
                {
                    enumerator.Dispose();
                }
            }
            else
            {
                capture = new WasapiCapture();
            }

            StartCapture(capture);
        }
        catch (Exception error)
        {
            Error = error.Message;
            Stop();
        }
    }

    private void StartCapture(IWaveIn capture)
    {
        capture.DataAvailable += OnDataAvailable;
        capture.RecordingStopped += OnRecordingStopped;
        _capture = capture;
        capture.StartRecording();
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            Error = e.Exception.Message;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            WaveFormat? format = _capture?.WaveFormat;
            if (format is null || e.BytesRecorded <= 0)
            {
                return;
            }

            float peak = ComputePeak(e.Buffer, e.BytesRecorded, format);
            if (peak <= 0)
            {
                return;
            }

            long bits = BitConverter.DoubleToInt64Bits(peak);
            if (peak > BitConverter.Int64BitsToDouble(Interlocked.Read(ref _peakBits)))
            {
                Interlocked.Exchange(ref _peakBits, bits);
            }
        }
        catch (Exception)
        {
            // A meter error must never tear down the capture thread.
        }
    }

    private static float ComputePeak(byte[] buffer, int bytes, WaveFormat format)
    {
        float peak = 0;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            int samples = bytes / 4;
            for (int i = 0; i < samples; i++)
            {
                float sample = BitConverter.ToSingle(buffer, i * 4);
                if (!float.IsFinite(sample))
                {
                    continue;
                }

                float value = MathF.Abs(sample);
                if (value > peak)
                {
                    peak = value;
                }
            }
        }
        else if (format.BitsPerSample == 16)
        {
            int samples = bytes / 2;
            for (int i = 0; i < samples; i++)
            {
                short sample = BitConverter.ToInt16(buffer, i * 2);
                float value = Math.Abs(sample / 32768f);
                if (value > peak)
                {
                    peak = value;
                }
            }
        }
        else if (format.BitsPerSample == 24)
        {
            int samples = bytes / 3;
            for (int i = 0; i < samples; i++)
            {
                int offset = i * 3;
                int sample = buffer[offset] | (buffer[offset + 1] << 8) | ((sbyte)buffer[offset + 2] << 16);
                float value = Math.Abs(sample / 8388608f);
                if (value > peak)
                {
                    peak = value;
                }
            }
        }
        else if (format.BitsPerSample == 32)
        {
            int samples = bytes / 4;
            for (int i = 0; i < samples; i++)
            {
                int sample = BitConverter.ToInt32(buffer, i * 4);
                float value = MathF.Abs(sample / 2147483648f);
                if (value > peak)
                {
                    peak = value;
                }
            }
        }

        return peak;
    }

    public void Stop()
    {
        IWaveIn? capture = _capture;
        _capture = null;
        if (capture is not null)
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            try
            {
                capture.StopRecording();
            }
            catch (Exception)
            {
                // Stopping an unplugged device must not throw.
            }

            try
            {
                capture.Dispose();
            }
            catch (Exception)
            {
                // Same.
            }
        }

        MMDevice? device = _ownedDevice;
        _ownedDevice = null;
        if (device is not null)
        {
            try
            {
                device.Dispose();
            }
            catch (Exception)
            {
                // Same.
            }
        }

        Interlocked.Exchange(ref _peakBits, 0);
    }

    public void Dispose() => Stop();
}
