using System.Globalization;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DubStemMix.App.Services;

/// <summary>One selectable device. The id encodes the backend so it can be resolved without the list.</summary>
public sealed record AudioDeviceOption(string Id, string Name, string Backend, string DisplayName);

/// <summary>The audio choices applied from the settings window and stored in settings.json.</summary>
public sealed record AudioSettingsSelection(
    string OutputDeviceId,
    string OutputDeviceName,
    string InputDeviceId,
    string InputDeviceName,
    int BufferFrames);

internal static class AudioDeviceIds
{
    public const string WinMmPrefix = "winmm:";
    public const string WinMmInputPrefix = "winmm-in:";
    public const string WasapiPrefix = "wasapi:";
    public const string WasapiInputPrefix = "wasapi-in:";

    public static bool TryWinMm(string? id, string prefix, out int deviceNumber)
    {
        deviceNumber = -1;
        if (id is null || !id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        return int.TryParse(id[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture,
                   out deviceNumber)
               && deviceNumber >= 0;
    }

    public static bool TryWasapi(string? id, string prefix, out string? endpointId)
    {
        endpointId = null;
        if (id is null || !id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string suffix = id[prefix.Length..];
        endpointId = suffix.Length == 0 || suffix.Equals("default", StringComparison.OrdinalIgnoreCase)
            ? null
            : suffix;
        return true;
    }
}

/// <summary>
/// Lists output (render) and input (capture) devices from WASAPI shared mode and WinMM. Enumeration
/// failures are swallowed: a machine with no sound card shows only the system default entry.
/// </summary>
public static class AudioDeviceCatalog
{
    public const string DefaultId = "default";

    public static IReadOnlyList<AudioDeviceOption> Outputs() => Enumerate(isInput: false);

    public static IReadOnlyList<AudioDeviceOption> Inputs() => Enumerate(isInput: true);

    private static List<AudioDeviceOption> Enumerate(bool isInput)
    {
        var raw = new List<AudioDeviceOption>
        {
            new(DefaultId, "System default", "WASAPI shared", string.Empty),
        };

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDeviceCollection collection = enumerator.EnumerateAudioEndPoints(
                isInput ? DataFlow.Capture : DataFlow.Render, DeviceState.Active);
            var devices = new List<MMDevice>();
            try
            {
                foreach (MMDevice device in collection)
                {
                    devices.Add(device);
                    string name;
                    try
                    {
                        name = device.FriendlyName;
                    }
                    catch (Exception)
                    {
                        name = isInput ? "Capture device" : "Output device";
                    }

                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    string id = isInput
                        ? AudioDeviceIds.WasapiInputPrefix + device.ID
                        : AudioDeviceIds.WasapiPrefix + device.ID;
                    raw.Add(new AudioDeviceOption(id, name.Trim(), "WASAPI shared", string.Empty));
                }
            }
            finally
            {
                foreach (MMDevice device in devices)
                {
                    try
                    {
                        device.Dispose();
                    }
                    catch (Exception)
                    {
                        // A disappearing endpoint must not hide the remaining devices.
                    }
                }

                if (collection is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
        catch (Exception)
        {
            // WASAPI enumeration is unavailable; WinMM may still list devices.
        }

        try
        {
            if (isInput)
            {
                int count = WaveIn.DeviceCount;
                for (int i = 0; i < count; i++)
                {
                    string name = WaveIn.GetCapabilities(i).ProductName;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = $"WaveIn {i + 1}";
                    }

                    raw.Add(new AudioDeviceOption(AudioDeviceIds.WinMmInputPrefix + i, name.Trim(), "WinMM", string.Empty));
                }
            }
            else
            {
                int count = WaveOut.DeviceCount;
                for (int i = 0; i < count; i++)
                {
                    string name = WaveOut.GetCapabilities(i).ProductName;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = $"WaveOut {i + 1}";
                    }

                    raw.Add(new AudioDeviceOption(AudioDeviceIds.WinMmPrefix + i, name.Trim(), "WinMM", string.Empty));
                }
            }
        }
        catch (Exception)
        {
            // WinMM is unavailable; keep the WASAPI entries.
        }

        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (AudioDeviceOption option in raw)
        {
            totals[option.Name] = totals.GetValueOrDefault(option.Name) + 1;
        }

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<AudioDeviceOption>(raw.Count);
        foreach (AudioDeviceOption option in raw)
        {
            string name = option.Name;
            if (option.Id != DefaultId && totals[option.Name] > 1)
            {
                int index = seen.GetValueOrDefault(option.Name) + 1;
                seen[option.Name] = index;
                name = $"{name} ({index})";
            }

            result.Add(option with { Name = name, DisplayName = $"{name} · {option.Backend}" });
        }

        return result;
    }
}
