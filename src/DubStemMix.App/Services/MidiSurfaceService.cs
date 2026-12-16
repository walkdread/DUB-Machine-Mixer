using DubStemMix.Core.Control;
using DubStemMix.Core.Midi;
using NAudio.Midi;

namespace DubStemMix.App.Services;

/// <summary>
/// Finds the MIDImix by name, keeps the input open across hot-plugs, decodes its messages and
/// lights the LEDs after every mix change. All hardware failures become a status string.
/// </summary>
public sealed class MidiSurfaceService : IDisposable
{
    private readonly ControllerProfile _profile;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _scanTimer;
    private MidiIn? _input;
    private MidiOut? _output;
    private int _inDevice = -1;
    private int _outDevice = -1;
    private bool _disposed;
    private DateTime _lastMessage = DateTime.UtcNow;

    public MidiSurfaceService(ControllerProfile profile)
    {
        _profile = profile;
        _scanTimer = new System.Threading.Timer(_ => Scan(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    public event Action<SurfaceEvent>? SurfaceEventReceived;
    public event Action? StatusChanged;

    public bool Connected => _input is not null;
    public bool LedsConnected => _output is not null;
    public string StatusText { get; private set; } = "MIDIMIX not found";
    public string LastMessage { get; private set; } = string.Empty;

    public void RefreshLeds(SurfaceController controller)
    {
        lock (_gate)
        {
            if (_output is null)
            {
                return;
            }

            for (int strip = 0; strip < SurfaceController.SurfaceStripCount; strip++)
            {
                SendNoteNoLock(_profile.MuteNotes[strip], controller.GetLed(SurfaceButton.Mute, strip));
                SendNoteNoLock(_profile.SoloNotes[strip], controller.GetLed(SurfaceButton.Solo, strip));
                SendNoteNoLock(_profile.RecArmNotes[strip], controller.GetLed(SurfaceButton.RecArm, strip));
            }

            SendNoteNoLock(_profile.BankLeftNote, controller.BankLeftLed);
            SendNoteNoLock(_profile.BankRightNote, controller.BankRightLed);
            if (_profile.SoloModeNote is { } soloMode)
            {
                SendNoteNoLock(soloMode, false);
            }
        }
    }

    public void SendNote(int note, bool on)
    {
        lock (_gate)
        {
            SendNoteNoLock(note, on);
        }
    }

    private void SendNoteNoLock(int note, bool on)
    {
        try
        {
            _output?.Send(0x90 | (note << 8) | ((on ? 127 : 0) << 16));
        }
        catch
        {
            // A yanked interface can throw on every send. The scan will notice and close it.
        }
    }

    private void Scan()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            int inputs = MidiIn.NumberOfDevices;
            int outputs = MidiOut.NumberOfDevices;
            int inIndex = FindDevice(inputs, i => MidiIn.DeviceInfo(i).ProductName);
            int outIndex = FindDevice(outputs, i => MidiOut.DeviceInfo(i).ProductName);

            if (inIndex >= 0 && (_input is null || inIndex != _inDevice))
            {
                OpenInput(inIndex);
            }
            else if (inIndex < 0 && _input is not null)
            {
                CloseInput();
            }

            if (outIndex >= 0 && (_output is null || outIndex != _outDevice))
            {
                OpenOutput(outIndex);
            }
            else if (outIndex < 0 && _output is not null)
            {
                CloseOutput();
            }

            if (_input is not null && DateTime.UtcNow - _lastMessage > TimeSpan.FromSeconds(15))
            {
                // The cable may have been pulled without Windows reporting it to the old handle.
                if (inIndex < 0)
                {
                    CloseInput();
                }
            }

            SetStatus(_input is not null
                ? $"MIDIMIX · {MidiIn.DeviceInfo(_inDevice).ProductName}"
                : "MIDIMIX not found");
        }
        catch (Exception error)
        {
            SetStatus($"MIDI error · {error.Message}");
        }
    }

    private int FindDevice(int count, Func<int, string> name)
    {
        for (int i = 0; i < count; i++)
        {
            string product;
            try
            {
                product = name(i);
            }
            catch
            {
                continue;
            }

            if (product.Contains(_profile.DeviceNameContains, StringComparison.OrdinalIgnoreCase)
                || product.Contains("MIDImix", StringComparison.OrdinalIgnoreCase)
                || product.Contains("Akai", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void OpenInput(int index)
    {
        CloseInput();
        var input = new MidiIn(index) { };
        input.MessageReceived += OnMessage;
        input.Start();
        _input = input;
        _inDevice = index;
        _lastMessage = DateTime.UtcNow;
    }

    private void CloseInput()
    {
        if (_input is null)
        {
            return;
        }

        try
        {
            _input.Stop();
            _input.MessageReceived -= OnMessage;
            _input.Dispose();
        }
        catch
        {
            // ignore
        }
        finally
        {
            _input = null;
            _inDevice = -1;
        }
    }

    private void OpenOutput(int index)
    {
        CloseOutput();
        try
        {
            _output = new MidiOut(index);
            _outDevice = index;
        }
        catch
        {
            _output = null;
            _outDevice = -1;
        }
    }

    private void CloseOutput()
    {
        if (_output is null)
        {
            return;
        }

        try
        {
            _output.Dispose();
        }
        catch
        {
            // ignore
        }
        finally
        {
            _output = null;
            _outDevice = -1;
        }
    }

    private void OnMessage(object? sender, MidiInMessageEventArgs e)
    {
        _lastMessage = DateTime.UtcNow;
        int status = e.RawMessage & 0xFF;
        int data1 = (e.RawMessage >> 8) & 0xFF;
        int data2 = (e.RawMessage >> 16) & 0xFF;
        SurfaceEvent? decoded = _profile.Decode(status, data1, data2);
        if (decoded is { } value)
        {
            SurfaceEventReceived?.Invoke(value);
        }
        else if (ControllerProfile.UnmappedDescription(status, data1) is { } unmapped)
        {
            LastMessage = unmapped;
        }
    }

    private void SetStatus(string status)
    {
        if (StatusText == status)
        {
            return;
        }

        StatusText = status;
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _scanTimer.Dispose();
        lock (_gate)
        {
            if (_output is not null)
            {
                for (int strip = 0; strip < 8; strip++)
                {
                    SendNoteNoLock(_profile.MuteNotes[strip], false);
                    SendNoteNoLock(_profile.SoloNotes[strip], false);
                    SendNoteNoLock(_profile.RecArmNotes[strip], false);
                }

                SendNoteNoLock(_profile.BankLeftNote, false);
                SendNoteNoLock(_profile.BankRightNote, false);
            }

            CloseInput();
            CloseOutput();
        }
    }
}
