using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DubStemMix.App.Services;
using DubStemMix.Core.Audio;
using DubStemMix.Core.Control;
using DubStemMix.Core.Midi;
using DubStemMix.Core.Models;
using DubStemMix.Core.Projects;
using DubStemMix.Core.Separation;
using Microsoft.Win32;

namespace DubStemMix.App.ViewModels;

/// <summary>
/// The whole console: one source of truth for the window, the MIDI surface and the audio engine.
/// Structural edits rebuild the project; performance edits only refresh the snapshot.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings; private readonly AudioOutputService _audio;
    private readonly MidiSurfaceService _midi;
    private readonly WavRecorder _recorder;
    private readonly ModelStore _modelStore;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _meterTimer;
    private readonly List<DateTime> _taps = [];
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _separationCts;
    private int _sessionRevision;

    private string _projectPath = string.Empty;
    private string _poolSource = string.Empty;
    private bool _separationActive;
    private double _separationProgress;
    private string _separationStatus = string.Empty;
    private string _modelStatusText = string.Empty;
    private DateTime _splitStartedUtc;
    private string _title = "UNTITLED SESSION";
    private bool _dirty;
    private bool _disposed;
    private bool _confirming;
    private bool _updating;
    private bool _isPlaying;
    private bool _isRecording;
    private bool _loop = true;
    private bool _delaySync;
    private double _bpm = 120;
    private double _masterFader = 0.8;
    private double _masterLevel;
    private double _masterLevelR;
    private double _gainReduction;
    private double _progress;
    private string _positionText = "0:00.0";
    private string _durationText = "0:00";
    private string _remainingText = "−0:00";
    private string _notice = string.Empty;
    private string _midiStatus = "MIDIMIX scanning…";
    private string _midiDetail = "Looking for an Akai MIDI Mix";
    private string _audioName = "No audio device";
    private string _audioDetail = string.Empty;
    private string _dspText = "DSP idle";
    private string _masterFooter = "LIMITER ON";
    private float[] _peaks = [];
    private int _selectedStrip = -1;
    private int _tick;
    private bool _hitHeld;
    private bool _lastRoll;
    private string _outputDeviceId = AudioDeviceCatalog.DefaultId;
    private string _outputDeviceName = "System default";
    private string _inputDeviceId = AudioDeviceCatalog.DefaultId;
    private string _inputDeviceName = "System default";
    private int _bufferFrames = AudioBufferOptions.DefaultFrames;
    private string _inputName = "System default";
    private string _inputDetail = string.Empty;
    private LegacyLibrary? _library;
    private string _libraryPath = string.Empty;
    private LegacyLibraryEntry? _currentLibraryEntry;
    private LibrarySongViewModel? _selectedLibrarySong;
    private bool _isLibraryOpen;

    public MainViewModel()
    {
        _settings = SettingsService.Load();
        _outputDeviceId = string.IsNullOrWhiteSpace(_settings.OutputDeviceId)
            ? AudioDeviceCatalog.DefaultId
            : _settings.OutputDeviceId;
        _outputDeviceName = string.IsNullOrWhiteSpace(_settings.OutputDeviceName)
            ? "System default"
            : _settings.OutputDeviceName;
        _inputDeviceId = string.IsNullOrWhiteSpace(_settings.InputDeviceId)
            ? AudioDeviceCatalog.DefaultId
            : _settings.InputDeviceId;
        _inputDeviceName = string.IsNullOrWhiteSpace(_settings.InputDeviceName)
            ? "System default"
            : _settings.InputDeviceName;
        _bufferFrames = AudioBufferOptions.Normalize(_settings.AudioBufferFrames);
        AudioDeviceInfo device = AudioOutputService.ProbeDefaultDevice();
        Engine = new AudioEngine(device.SampleRate);
        State = new MixState();
        Controller = new SurfaceController(State);
        _audio = new AudioOutputService();
        _audio.Start(Engine, device, new AudioOutputRequest(_outputDeviceId, _outputDeviceName, _bufferFrames));
        _recorder = new WavRecorder(Engine);
        _modelStore = new ModelStore(ModelStore.DefaultDirectory);

        Buses =
        [
            new BusViewModel(SendBus.delay, "DELAY", Theme.Gold, OpenBus),
            new BusViewModel(SendBus.reverb, "REVERB", Theme.Green, OpenBus, CycleBusModel),
            new BusViewModel(SendBus.bus3, "PHASER", Theme.Red, OpenBus, CycleBusModel),
        ];

        for (int i = 0; i < MixState.StripCount; i++)
        {
            Strips.Add(new StripViewModel(this, i));
        }

        foreach (RecentProject project in _settings.RecentProjects.Take(4))
        {
            RecentProjects.Add(project);
        }

        _midi = new MidiSurfaceService(ControllerProfile.MidiMix);
        _midi.SurfaceEventReceived += OnMidiEvent;
        _midi.StatusChanged += () => Dispatch(() =>
        {
            UpdateMidiStatus();
            RefreshLeds();
        });

        Controller.Changed += () => Dispatch(OnSurfaceChanged);
        Controller.PageChanged += () => Dispatch(RefreshPage);
        Controller.InstrumentsChanged += () => Dispatch(ApplyGestures);
        Controller.PanicRequested += () => Dispatch(() =>
        {
            Engine.ClearEffects();
            _hitHeld = false;
            _lastRoll = false;
            Notice = "PANIC · effects cleared";
        });
        Controller.LedsChanged += () => Dispatch(RefreshLeds);
        Engine.PlaybackEnded += () => Dispatch(() =>
        {
            IsPlaying = false;
            UpdateClock();
            AutoAdvanceLibrary();
        });

        BuildCommands();
        ResetSession();
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        _meterTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(90),
        };
        _meterTimer.Tick += (_, _) => RefreshMeters();
        _meterTimer.Start();

        UpdateMidiStatus();
        UpdateAudioStatus();
        UpdateInputStatus();
        UpdateModelStatus();
        RefreshPage();
        ApplySnapshot();
        RefreshLeds();
        if (!string.IsNullOrWhiteSpace(_settings.LastLibraryPath) && File.Exists(_settings.LastLibraryPath))
        {
            TryOpenLibrary(_settings.LastLibraryPath, showErrors: false);
        }
    }

    public AudioEngine Engine { get; }
    public MixState State { get; }
    public SurfaceController Controller { get; }
    public ObservableCollection<StripViewModel> Strips { get; } = [];
    public ObservableCollection<BusViewModel> Buses { get; }
    public ObservableCollection<RecentProject> RecentProjects { get; } = [];
    public ObservableCollection<LibrarySongViewModel> LibrarySongs { get; } = [];

    public ICommand PlayPauseCommand { get; private set; } = null!;
    public ICommand StopCommand { get; private set; } = null!;
    public ICommand LoopCommand { get; private set; } = null!;
    public ICommand OpenCommand { get; private set; } = null!;
    public ICommand SaveCommand { get; private set; } = null!;
    public ICommand SaveAsCommand { get; private set; } = null!;
    public ICommand NewCommand { get; private set; } = null!;
    public ICommand RecordCommand { get; private set; } = null!;
    public ICommand PageCommand { get; private set; } = null!;
    public ICommand PanicCommand { get; private set; } = null!;
    public ICommand RewindCommand { get; private set; } = null!;
    public ICommand ClearSoloCommand { get; private set; } = null!;
    public ICommand TapCommand { get; private set; } = null!;
    public ICommand BpmUpCommand { get; private set; } = null!;
    public ICommand BpmDownCommand { get; private set; } = null!;
    public ICommand DelaySyncCommand { get; private set; } = null!;
    public ICommand OpenRecentCommand { get; private set; } = null!;
    public ICommand LoadStemCommand { get; private set; } = null!;
    public ICommand ClearStemCommand { get; private set; } = null!;
    public ICommand RenameStemCommand { get; private set; } = null!;
    public ICommand SplitSongCommand { get; private set; } = null!;
    public ICommand CancelSeparationCommand { get; private set; } = null!;
    public ICommand OpenLibraryCommand { get; private set; } = null!;
    public ICommand ToggleLibraryCommand { get; private set; } = null!;
    public ICommand CloseLibraryCommand { get; private set; } = null!;
    public ICommand AddLibrarySongsCommand { get; private set; } = null!;
    public ICommand SaveLibraryCommand { get; private set; } = null!;
    public ICommand LoadLibrarySongCommand { get; private set; } = null!;
    public ICommand SplitLibrarySongCommand { get; private set; } = null!;
    public ICommand MoveLibrarySongUpCommand { get; private set; } = null!;
    public ICommand MoveLibrarySongDownCommand { get; private set; } = null!;
    public ICommand OpenAudioSettingsCommand { get; private set; } = null!;

    public MixSnapshot Snapshot => Engine.Snapshot;

    public string Title
    {
        get => _title;
        private set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public string WindowTitle => $"{Title} · DubStemMix";

    public string ProjectFileLabel => string.IsNullOrEmpty(_projectPath)
        ? "untitled.dubstem"
        : Path.GetFileName(_projectPath);

    public string SavedState => _dirty ? "UNSAVED" : "SAVED";

    public string StemSummary
    {
        get
        {
            int count = Engine.Tracks.Count;
            return count == 0 ? "NO STEMS YET" : $"{count} STEM{(count == 1 ? "" : "S")} · {DurationText}";
        }
    }

    public bool HasStems => Engine.HasTracks;

    public bool Dropping => Controller.Dropping;
    public bool Holding => Controller.Holding;
    public bool TapeStopping => Controller.TapeStopping;

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(PlayGlyph));
            }
        }
    }

    public string PlayGlyph => IsPlaying ? "❚❚" : "▶";

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (SetProperty(ref _isRecording, value))
            {
                OnPropertyChanged(nameof(RecordLabel));
            }
        }
    }

    public string RecordLabel => IsRecording ? "STOP" : "REC";

    public bool Loop => _loop;
    public bool DelaySync => _delaySync;

    public double Bpm
    {
        get => _bpm;
        private set
        {
            if (SetProperty(ref _bpm, Math.Clamp(value, 30, 300)))
            {
                OnPropertyChanged(nameof(BpmText));
            }
        }
    }

    public string BpmText => Bpm.ToString("0.0", CultureInfo.InvariantCulture);

    public double MasterFader
    {
        get => _masterFader;
        set
        {
            if (_updating)
            {
                return;
            }

            double clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(clamped - _masterFader) < 0.000001)
            {
                return;
            }

            _masterFader = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MasterFaderText));
            State.SetMasterFader(clamped);
            Controller.ReleaseMaster();
            AfterUiEdit(markDirty: false);
        }
    }

    public string MasterFaderText => $"{Math.Round(MasterFader * 100)}";

    public double MasterLevel
    {
        get => _masterLevel;
        private set => SetProperty(ref _masterLevel, value);
    }

    public double MasterLevelR
    {
        get => _masterLevelR;
        private set => SetProperty(ref _masterLevelR, value);
    }

    public string MasterLevelText => MasterPeakText(_masterLevel);
    public string MasterLevelRText => MasterPeakText(_masterLevelR);

    public double GainReduction
    {
        get => _gainReduction;
        private set => SetProperty(ref _gainReduction, value);
    }

    public string MasterFooter
    {
        get => _masterFooter;
        private set => SetProperty(ref _masterFooter, value);
    }

    public string DspText
    {
        get => _dspText;
        private set => SetProperty(ref _dspText, value);
    }

    public bool IsMixPage => State.Page == ConsolePage.Mix;
    public bool IsFxPage => State.Page == ConsolePage.Fx;
    public bool IsMasterPage => State.Page == ConsolePage.Master;

    public string PositionText
    {
        get => _positionText;
        private set => SetProperty(ref _positionText, value);
    }

    public string DurationText
    {
        get => _durationText;
        private set
        {
            if (SetProperty(ref _durationText, value))
            {
                OnPropertyChanged(nameof(StemSummary));
            }
        }
    }

    public string RemainingText
    {
        get => _remainingText;
        private set => SetProperty(ref _remainingText, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public float[] Peaks
    {
        get => _peaks;
        private set => SetProperty(ref _peaks, value);
    }

    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
            {
                OnPropertyChanged(nameof(HasNotice));
            }
        }
    }

    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);
    public bool HasRecentProjects => RecentProjects.Count > 0;

    public bool SeparationActive
    {
        get => _separationActive;
        private set
        {
            if (SetProperty(ref _separationActive, value))
            {
                OnPropertyChanged(nameof(CanSplit));
                (SplitSongCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (CancelSeparationCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (SplitLibrarySongCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanSplit => !SeparationActive;

    public double SeparationProgress
    {
        get => _separationProgress;
        private set => SetProperty(ref _separationProgress, value);
    }

    public string SeparationStatus
    {
        get => _separationStatus;
        private set => SetProperty(ref _separationStatus, value);
    }

    public string ModelStatusText
    {
        get => _modelStatusText;
        private set => SetProperty(ref _modelStatusText, value);
    }
    public bool MidiConnected { get; private set; }
    public bool AudioOnline { get; private set; }

    public string MidiStatus
    {
        get => _midiStatus;
        private set => SetProperty(ref _midiStatus, value);
    }

    public string MidiDetail
    {
        get => _midiDetail;
        private set => SetProperty(ref _midiDetail, value);
    }

    public string AudioName
    {
        get => _audioName;
        private set => SetProperty(ref _audioName, value);
    }

    public string AudioDetail
    {
        get => _audioDetail;
        private set => SetProperty(ref _audioDetail, value);
    }

    public string InputName
    {
        get => _inputName;
        private set => SetProperty(ref _inputName, value);
    }

    public string InputDetail
    {
        get => _inputDetail;
        private set => SetProperty(ref _inputDetail, value);
    }

    public bool IsLibraryOpen
    {
        get => _isLibraryOpen;
        private set => SetProperty(ref _isLibraryOpen, value);
    }

    public bool HasLibrary => _library is not null;
    public bool ShowLibraryEmpty => LibrarySongs.Count == 0;
    public string LibraryTitle => _library is null ? "NO LIBRARY OPEN" : Path.GetFileName(_libraryPath).ToUpperInvariant();

    public string LibraryEmptyText => _library is null
        ? "Open a .dubset library to see its playlist"
        : "This library is empty · add songs";

    public string LibrarySummary
    {
        get
        {
            if (_library is null)
            {
                return "OPEN OR CREATE A PLAYLIST";
            }

            int total = LibrarySongs.Count;
            int ready = LibrarySongs.Count(song => song.HasStems);
            int split = LibrarySongs.Count(song => song.CanSplit);
            int missing = LibrarySongs.Count(song => song.IsMissing);
            string text = $"{total} SONG{(total == 1 ? "" : "S")} · {ready} WITH STEMS · {split} WITHOUT STEMS";
            return missing > 0 ? text + $" · {missing} MISSING" : text;
        }
    }

    public LibrarySongViewModel? SelectedLibrarySong
    {
        get => _selectedLibrarySong;
        set
        {
            if (SetProperty(ref _selectedLibrarySong, value))
            {
                (LoadLibrarySongCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (SplitLibrarySongCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public int SelectedStrip
    {
        get => _selectedStrip;
        private set
        {
            if (SetProperty(ref _selectedStrip, value))
            {
                for (int i = 0; i < Strips.Count; i++)
                {
                    Strips[i].IsSelected = i == value;
                }
            }
        }
    }

    public void SelectStrip(int index)
    {
        if (index is >= 0 and < MixState.StripCount)
        {
            SelectedStrip = index;
        }
    }

    public void SetPage(string page)
    {
        ConsolePage target = page.ToLowerInvariant() switch
        {
            "fx" => ConsolePage.Fx,
            "master" => ConsolePage.Master,
            _ => ConsolePage.Mix,
        };
        SetPage(target);
    }

    public void SetPage(ConsolePage page)
    {
        if (Controller.Page == page)
        {
            RefreshPage();
            return;
        }

        Controller.SetPage(page);
    }

    public void OpenBus(BusViewModel bus) => SetPage(ConsolePage.Fx);

    public void CycleBusModel(BusViewModel bus)
    {
        if (bus.Bus == SendBus.reverb)
        {
            State.Buses[1].Model = State.Buses[1].Model == "spring" ? "plate" : "spring";
            Notice = $"REVERB · {State.Buses[1].Model.ToUpperInvariant()}";
        }
        else if (bus.Bus == SendBus.bus3)
        {
            State.Buses[2].Model = State.Buses[2].Model == "flanger" ? "phaser" : "flanger";
            Notice = $"SPACE · {State.Buses[2].Model.ToUpperInvariant()}";
        }

        AfterUiEdit();
    }
    public void ToggleMuteOrSolo(int strip)
    {
        if (strip is < 0 or >= MixState.StripCount)
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            State.ToggleSolo(strip);
        }
        else
        {
            State.ToggleMute(strip);
        }

        AfterUiEdit(refreshLeds: true, markDirty: false);
    }

    public void ToggleThrow(int strip)
    {
        if (strip is < 0 or >= MixState.StripCount)
        {
            return;
        }

        State.Strips[strip].Throw = !State.Strips[strip].Throw;
        AfterUiEdit(refreshLeds: true, markDirty: false);
    }

    public void ToggleKeep(int strip)
    {
        if (strip is < 0 or >= MixState.StripCount)
        {
            return;
        }

        State.Strips[strip].Keep = !State.Strips[strip].Keep;
        AfterUiEdit();
    }

    public void SetFaderFromUi(int strip, double value)
    {
        State.SetFader(strip, value);
        Controller.ReleaseFader(strip);
        AfterUiEdit(markDirty: false);
    }

    public void SetEffectGesture(EffectGesture gesture, bool on) => Controller.SetEffectGesture(gesture, on);

    public void SetInstrumentGesture(InstrumentGesture gesture, bool on) => Controller.SetInstrumentGesture(gesture, on);

    /// <summary>Momentary master gestures: drop, hold and crash use the same engine handlers as the surface.</summary>
    public void SetMasterGesture(string gesture, bool on)
    {
        switch (gesture)
        {
            case "drop":
                Controller.SetDropping(on);
                break;
            case "hold":
                Controller.SetEffectGesture(EffectGesture.Hold, on);
                break;
            case "crash":
                Controller.SetEffectGesture(EffectGesture.TapeStop, on);
                break;
        }
    }

    public void SetDropping(bool dropping) => Controller.SetDropping(dropping);

    public void CycleSirenWave()
    {
        double current = State.GetFx(FXParameter.sirenWave);
        State.SetFx(FXParameter.sirenWave, current >= 0.5 ? 0 : 1);
        AfterUiEdit();
    }

    public void CycleSyndrumRoll()
    {
        int current = (int)FXParameter.syndrumRoll.Value(State.GetFx(FXParameter.syndrumRoll));
        int next = (current + 1) % FXParameterExtensions.RollDivisions.Length;
        State.SetFx(FXParameter.syndrumRoll,
            FXParameterExtensions.Step(next, FXParameterExtensions.RollDivisions.Length));
        AfterUiEdit();
    }

    public void SeekFraction(double fraction)
    {
        Engine.Seek(Engine.Duration * Math.Clamp(fraction, 0, 1));
        UpdateClock();
    }

    public void TapTempo()
    {
        DateTime now = DateTime.UtcNow;
        if (_taps.Count > 0 && now - _taps[^1] > TimeSpan.FromSeconds(2.5))
        {
            _taps.Clear();
        }

        _taps.Add(now);
        if (_taps.Count > 6)
        {
            _taps.RemoveAt(0);
        }

        if (_taps.Count >= 2)
        {
            double average = _taps.Zip(_taps.Skip(1), (a, b) => (b - a).TotalMilliseconds).Average();
            if (average > 120)
            {
                Bpm = 60000 / average;
                State.Bpm = Bpm;
                AfterUiEdit();
            }
        }
    }

    public void AdjustBpm(double delta)
    {
        Bpm = Bpm + delta;
        State.Bpm = Bpm;
        AfterUiEdit();
    }

    public void ToggleLoop()
    {
        _loop = !_loop;
        State.Loop = _loop;
        OnPropertyChanged(nameof(Loop));
        AfterUiEdit();
    }

    public void ToggleDelaySync()
    {
        _delaySync = !_delaySync;
        State.DelaySync = _delaySync;
        OnPropertyChanged(nameof(DelaySync));
        AfterUiEdit();
    }

    public void TogglePlay()
    {
        if (!Engine.HasTracks)
        {
            Notice = "Load a stem before pressing play";
            return;
        }

        if (Engine.IsPlaying)
        {
            Engine.Pause();
        }
        else
        {
            Engine.Play();
        }

        IsPlaying = Engine.IsPlaying;
        if (IsPlaying)
        {
            Notice = string.Empty;
        }
    }

    public void StopPlayback()
    {
        Engine.Stop();
        IsPlaying = false;
        UpdateClock();
    }

    public void Rewind()
    {
        Engine.Seek(0);
        UpdateClock();
        Notice = "Rewound to the top";
    }

    public void Panic()
    {
        Controller.Panic();
        Engine.ClearEffects();
        Notice = "PANIC · effects and gestures cleared";
    }

    public void ClearSolo()
    {
        bool any = false;
        foreach (StripState strip in State.Strips)
        {
            if (!strip.Solo)
            {
                continue;
            }

            strip.Solo = false;
            any = true;
        }

        if (any)
        {
            AfterUiEdit(refreshLeds: true);
        }
    }

    public void ToggleRecord()
    {
        if (IsRecording)
        {
            string? path = _recorder.Stop();
            IsRecording = false;
            OnPropertyChanged(nameof(RecordLabel));
            string dropped = _recorder.DroppedFrames > 0
                ? $" · {_recorder.DroppedFrames} frames dropped"
                : string.Empty;
            Notice = path is null ? "Recording stopped" : $"Saved · {path}{dropped}";
            if (path is not null)
            {
                _settings.RecordingsFolder = Path.GetDirectoryName(path);
                SettingsService.Save(_settings);
            }

            return;
        }

        try
        {
            string preferred = _settings.RecordingsFolder ?? SettingsService.DefaultRecordingsFolder;
            string folder = SettingsService.ResolveRecordingsFolder(preferred);
            string safe = Sanitize(Title.Length > 0 ? Title : "session");
            string path = Path.Combine(folder, $"{safe}-{DateTime.Now:yyyyMMdd-HHmmss}.wav");
            _recorder.Start(path);
            IsRecording = true;
            OnPropertyChanged(nameof(RecordLabel));
            Notice = folder.Equals(preferred, StringComparison.OrdinalIgnoreCase)
                ? $"Recording · {Path.GetFileName(path)}"
                : $"Recording · {Path.GetFileName(path)} (using fallback folder)";
        }
        catch (Exception error)
        {
            Notice = $"Could not record: {error.Message}";
            MessageBox.Show($"Could not start recording.\n\n{error.Message}", "DubStemMix",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void LoadStemDialog(int strip)
    {
        if (strip is < 0 or >= 6)
        {
            Notice = "Stems live on strips 1 to 6";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"Load a stem on strip {strip + 1}",
            Filter = "Audio files (*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a)|*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a|All files (*.*)|*.*",
            Multiselect = true,
            InitialDirectory = Directory.Exists(_settings.LastStemFolder ?? string.Empty)
                ? _settings.LastStemFolder
                : string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadStemFilesAsync(strip, dialog.FileNames);
        }
    }

    public void LoadStemDialogIntoFreeStrip()
    {
        for (int i = 0; i < 6; i++)
        {
            if (Strips[i].Track is null)
            {
                LoadStemDialog(i);
                return;
            }
        }

        Notice = "All six stem strips are full · clear one first";
    }

    /// <summary>Drops files from the sidebar or the waveform: the first empty stem strip wins.</summary>
    public void LoadStemsIntoFreeStrips(IEnumerable<string> files)
    {
        int free = -1;
        for (int i = 0; i < 6; i++)
        {
            if (Strips[i].Track is null)
            {
                free = i;
                break;
            }
        }

        string[] paths = files.Where(File.Exists).ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        if (free < 0)
        {
            Notice = "All six stem strips are full · clear one first";
            return;
        }

        _ = LoadStemFilesAsync(free, paths);
    }

    public async Task LoadStemFilesAsync(int startStrip, IEnumerable<string> files)
    {
        int strip = Math.Clamp(startStrip, 0, 5);
        string[] paths = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        CancellationToken token = _loadCts.Token;
        Mouse.OverrideCursor = Cursors.Wait;
        Notice = paths.Length == 1 ? "Loading stem…" : $"Loading {paths.Length} stems…";
        StopPlayback();
        var errors = new List<string>();
        var loaded = Engine.Tracks.ToList();
        int target = strip;
        int loadedCount = 0;

        try
        {
            foreach (string path in paths)
            {
                if (target > 5)
                {
                    errors.Add("No free strip for " + Path.GetFileName(path));
                    continue;
                }

                try
                {
                    string name = StemLoader.NameFromFile(path);
                    StemTrack track = await Task.Run(
                        () => StemLoader.Load(path, name, target, Engine.SampleRate, token), token);
                    loaded.RemoveAll(item => item.Strip == target);
                    loaded.Add(track);
                    StripViewModel view = Strips[target];
                    view.Track = track;
                    State.Strips[target].HasTrack = true;
                    State.Strips[target].FileName = Path.GetFileName(path);
                    State.Strips[target].Name = name;
                    if (State.Strips[target].Fader <= 0)
                    {
                        State.Strips[target].Fader = 0.8f;
                    }

                    _settings.LastStemFolder = Path.GetDirectoryName(path);
                    loadedCount++;
                    target = NextFreeStrip(loaded, target + 1);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception error)
                {
                    errors.Add($"{Path.GetFileName(path)}: {error.Message}");
                }
            }

            if (loadedCount > 0)
            {
                Engine.SetTracks(loaded);
                State.NotifyChanged();
                ApplySnapshot();
                RebuildWaveform();
                RefreshAllUi();
                RefreshLeds();
                IsPlaying = false;
                _currentLibraryEntry = null;
                MarkDirty();
                OnPropertyChanged(nameof(StemSummary));
                Notice = $"Loaded {loadedCount} stem{(loadedCount == 1 ? "" : "s")}";
                SettingsService.Save(_settings);
            }

            if (errors.Count > 0)
            {
                Notice = errors[0];
                MessageBox.Show(string.Join("\n", errors), "Some stems could not be loaded",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    public void ClearStrip(int strip)
    {
        if (strip is < 0 or >= 6)
        {
            return;
        }

        _loadCts?.Cancel();
        Engine.SetTracks(Engine.Tracks.Where(track => track.Strip != strip));
        Strips[strip].Track = null;
        StripState state = State.Strips[strip];
        state.HasTrack = false;
        state.FileName = string.Empty;
        state.Name = $"STRIP {strip + 1}";
        RebuildWaveform();
        State.NotifyChanged();
        ApplySnapshot();
        RefreshAllUi();
        IsPlaying = false;
        _currentLibraryEntry = null;
        MarkDirty();
        OnPropertyChanged(nameof(StemSummary));
        Notice = $"Strip {strip + 1} cleared";
    }

    public void RenameStrip(int strip)
    {
        if (strip is < 0 or >= MixState.StripCount)
        {
            return;
        }

        string? name = PromptWindow.Show("Rename strip", "Strip name", State.Strips[strip].Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        State.Strips[strip].Name = name.Trim().ToUpperInvariant();
        AfterUiEdit();
    }

    public void SplitSongDialog()
    {
        if (SeparationActive)
        {
            Notice = "A separation is already running";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Split a song into stems",
            Filter = "Audio files (*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a)|*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a|All files (*.*)|*.*",
            Multiselect = false,
            InitialDirectory = Directory.Exists(_settings.LastStemFolder ?? string.Empty)
                ? _settings.LastStemFolder
                : string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            SplitSong(dialog.FileName);
        }
    }

    /// <summary>Drops from the split zone: exactly one audio file makes a new session with four stems.</summary>
    public void SplitSongs(IEnumerable<string> files)
    {
        string[] paths = files.Where(File.Exists).ToArray();
        if (paths.Length != 1)
        {
            Notice = "Drop one audio file (WAV, MP3, AIFF, FLAC, M4A)";
            return;
        }

        SplitSong(paths[0]);
    }

    public void SplitSong(string path) => StartSplitSong(path, null);

    public void SplitSelectedLibrarySong()
    {
        if (_selectedLibrarySong is not { } song)
        {
            Notice = "Select a song in the library first";
            return;
        }

        if (song.HasStems)
        {
            Notice = $"{song.Title} already has stems";
            return;
        }

        if (!song.SourceExists)
        {
            Notice = $"Source file missing: {song.Entry.SourceFileName}";
            return;
        }

        StartSplitSong(song.Entry.SourcePath, song.Entry);
    }

    private void StartSplitSong(string path, LegacyLibraryEntry? libraryEntry)
    {
        if (SeparationActive)
        {
            Notice = "A separation is already running";
            return;
        }

        if (!File.Exists(path) || !IsSupportedSong(path))
        {
            Notice = "Drop one audio file (WAV, MP3, AIFF, FLAC, M4A)";
            return;
        }

        if (IsPlaying)
        {
            MessageBoxResult playing = MessageBox.Show(
                "Splitting a song takes several minutes of heavy CPU work and may cause audio dropouts. Stop playback first if you are performing.",
                "Split while playing?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (playing != MessageBoxResult.Yes)
            {
                return;
            }
        }

        if (!ConfirmDiscardChanges())
        {
            return;
        }

        bool download = !_modelStore.IsReady;
        if (download && !ConsentToDownload())
        {
            return;
        }

        int revision = _sessionRevision;
        Notice = string.Empty;
        var cts = new CancellationTokenSource();
        _separationCts = cts;
        _splitStartedUtc = DateTime.UtcNow;
        SeparationActive = true;
        SeparationProgress = 0;
        string title = libraryEntry?.DisplayTitle ?? StemLoader.NameFromFile(path);
        SeparationStatus = download
            ? $"Downloading engine · 0 / {Megabytes(ModelCatalog.TotalBytes)} MB"
            : $"Splitting {title} · starting…";
        _ = RunSeparationAsync(path, revision, download, cts, libraryEntry);
    }

    public void CancelSeparation()
    {
        if (!SeparationActive)
        {
            return;
        }

        _separationCts?.Cancel();
        SeparationStatus = "Cancelling split…";
    }

    /// <summary>Never a silent download (PRD § 12.2): size, source and license status are on the screen.</summary>
    private bool ConsentToDownload()
    {
        long megabytes = ModelCatalog.TotalBytes / 1_000_000;
        string message =
            $"Splitting songs needs the {ModelCatalog.Name} model: four files, {megabytes} MB in total, " +
            $"downloaded once from Hugging Face ({ModelCatalog.Repository}) into:\n\n{_modelStore.Directory}\n\n" +
            $"{ModelCatalog.LicenseNotice}\n\nDownload the model files now?";
        return MessageBox.Show(message, "Download the separation engine?", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private async Task RunSeparationAsync(string path, int revision, bool download, CancellationTokenSource cts,
        LegacyLibraryEntry? libraryEntry)
    {
        CancellationToken token = cts.Token;
        string title = libraryEntry?.DisplayTitle ?? StemLoader.NameFromFile(path);
        try
        {
            if (download)
            {
                await _modelStore.DownloadAsync((received, total) => Dispatch(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    SeparationProgress = total <= 0 ? 0 : Math.Clamp((double)received / total, 0, 1);
                    SeparationStatus =
                        $"Downloading engine · {received / 1_000_000} / {Megabytes(total)} MB";
                }), token);
                token.ThrowIfCancellationRequested();
                UpdateModelStatus();
            }

            if (_disposed)
            {
                return;
            }

            SeparationProgress = 0;
            SeparationStatus = $"Splitting {title} · starting…";
            string outputRoot = SettingsService.ResolveStemsFolder(_settings.StemsFolder);
            ModelStore store = _modelStore;
            SeparationResult result = await SeparationJob.RunAsync(
                path,
                outputRoot,
                () => new OnnxStemSeparator(store),
                progress => Dispatch(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    SeparationProgress = progress.Fraction;
                    SeparationStatus = DescribeProgress(title, progress, DateTime.UtcNow - _splitStartedUtc);
                }),
                token);
            token.ThrowIfCancellationRequested();
            if (_disposed)
            {
                return;
            }

            await LoadSeparatedAsync(result, path, title, revision, libraryEntry);
        }
        catch (OperationCanceledException)
        {
            if (!_disposed)
            {
                Notice = "Split cancelled";
            }
        }
        catch (Exception error)
        {
            if (!_disposed)
            {
                UpdateModelStatus();
                Notice = $"Split failed: {error.Message}";
                MessageBox.Show($"Split failed.\n\n{error.Message}", "DubStemMix",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_separationCts, cts))
            {
                _separationCts = null;
                cts.Dispose();
                SeparationActive = false;
                SeparationProgress = 0;
                SeparationStatus = string.Empty;
                UpdateModelStatus();
            }
        }
    }

    /// <summary>New session: the four stems in order on strips 1 to 4, the original kept in the project pool.</summary>
    private async Task LoadSeparatedAsync(SeparationResult result, string source, string title, int revision,
        LegacyLibraryEntry? libraryEntry)
    {
        if (_sessionRevision != revision && _dirty && !ConfirmDiscardChanges())
        {
            if (libraryEntry is not null)
            {
                libraryEntry.StemsFolder = result.Folder;
                RefreshLibrarySongs();
                Notice = TrySaveLibrary(out string? libraryError)
                    ? "Split finished · current session kept · library updated"
                    : $"Split finished · current session kept · could not save library: {libraryError}";
            }
            else
            {
                Notice = "Split finished · current session kept";
            }

            return;
        }

        ResetSession();
        var errors = new List<string>();
        var loaded = new List<StemTrack>();
        foreach (StemKind stem in StemKinds.All)
        {
            int strip = stem.StripIndex();
            if (!result.Stems.TryGetValue(stem, out string? path) || !File.Exists(path))
            {
                errors.Add($"{stem.Label()}: stem file missing");
                continue;
            }

            try
            {
                string name = stem.Label();
                StemTrack track = await Task.Run(() => StemLoader.Load(path, name, strip, Engine.SampleRate));
                loaded.Add(track);
                StripViewModel view = Strips[strip];
                view.Track = track;
                State.Strips[strip].HasTrack = true;
                State.Strips[strip].FileName = Path.GetFileName(path);
                State.Strips[strip].Name = name;
            }
            catch (Exception error)
            {
                errors.Add($"{stem.Label()}: {error.Message}");
            }
        }

        Engine.SetTracks(loaded);
        State.NotifyChanged();
        ApplySnapshot();
        RebuildWaveform();
        RefreshAllUi();
        RefreshLeds();
        IsPlaying = false;
        _poolSource = Path.GetFullPath(source);
        _projectPath = string.Empty;
        Title = title;
        MarkDirty();
        _settings.LastStemFolder = Path.GetDirectoryName(source);
        SettingsService.Save(_settings);
        OnPropertyChanged(nameof(ProjectFileLabel));
        OnPropertyChanged(nameof(StemSummary));
        Notice = result.Reused
            ? $"Loaded cached stems · {title}"
            : "Split complete · 4 stems on strips 1–4";

        if (libraryEntry is not null)
        {
            libraryEntry.StemsFolder = result.Folder;
            _currentLibraryEntry = libraryEntry;
            RefreshLibrarySongs();
            Notice = TrySaveLibrary(out string? libraryError)
                ? $"Split complete · library updated · {title}"
                : $"Split complete · could not save library: {libraryError}";
        }

        if (errors.Count > 0)
        {
            Notice = errors[0];
            MessageBox.Show(string.Join("\n", errors), "Some stems could not be loaded",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string DescribeProgress(string title, SeparationProgress progress, TimeSpan elapsed)
    {
        double fraction = progress.Fraction;
        string text = $"Splitting {title} · {progress.Stem.Label()}… {Math.Round(fraction * 100)} %";
        if (fraction > 0.02 && elapsed.TotalSeconds >= 1)
        {
            int remaining = (int)Math.Max(0, elapsed.TotalSeconds * (1 - fraction) / fraction);
            text += $" · {remaining / 60}:{remaining % 60:00} left";
        }

        return text;
    }

    private void UpdateModelStatus()
    {
        ModelStoreStatus status = _modelStore.Status;
        ModelStatusText = status.IsReady
            ? $"Engine ready · {ModelCatalog.Name}"
            : status.IsPartial
                ? $"Engine {status.Ready}/{status.Total} files · resumes download"
                : $"Engine not downloaded yet · {Megabytes(ModelCatalog.TotalBytes)} MB (asks first)";
    }

    private static bool IsSupportedSong(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".mp3" or ".aif" or ".aiff" or ".flac" or ".m4a";

    private static string Megabytes(long bytes) => (bytes / 1_000_000).ToString(CultureInfo.InvariantCulture);

    public void OpenProjectDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a DubStemMix project",
            Filter = "DubStemMix project (*.dubstem)|*.dubstem|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(_settings.LastProjectFolder ?? string.Empty)
                ? _settings.LastProjectFolder
                : string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            OpenProject(dialog.FileName);
        }
    }

    public void OpenProject(string path)
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        Project project;
        try
        {
            project = Project.Load(path);
        }
        catch (Exception error)
        {
            Notice = $"Could not open project: {error.Message}";
            MessageBox.Show(error.Message, "Could not open the project", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        ResetSession();
        _poolSource = project.Pool
            .Select(reference => reference.Resolve(path))
            .FirstOrDefault(resolved => resolved is not null)
            ?? project.Pool.FirstOrDefault()?.Path
            ?? string.Empty;
        var missing = new List<string>();
        var errors = new List<string>();
        var loaded = new List<StemTrack>();
        foreach (Project.StemEntry entry in project.Stems)
        {
            if (entry.Strip is < 0 or > 5)
            {
                continue;
            }

            string? resolved = entry.File.Resolve(path);
            if (resolved is null)
            {
                missing.Add(Path.GetFileName(entry.File.Path));
                continue;
            }

            try
            {
                StemTrack track = StemLoader.Load(resolved, StemLoader.NameFromFile(resolved), entry.Strip,
                    Engine.SampleRate);
                loaded.Add(track);
                StripViewModel view = Strips[entry.Strip];
                view.Track = track;
                State.Strips[entry.Strip].HasTrack = true;
                State.Strips[entry.Strip].FileName = Path.GetFileName(resolved);
            }
            catch (Exception error)
            {
                errors.Add($"{Path.GetFileName(resolved)}: {error.Message}");
            }
        }

        Engine.SetTracks(loaded);
        State.ApplyProject(project);

        for (int i = 0; i < Strips.Count; i++)
        {
            StripViewModel view = Strips[i];
            StemTrack? track = loaded.FirstOrDefault(item => item.Strip == i);
            view.Track = track;
            if (track is not null)
            {
                string name = project.StripName(i, StemLoader.NameFromFile(track.Path));
                State.Strips[i].Name = name;
                State.Strips[i].HasTrack = true;
                State.Strips[i].FileName = Path.GetFileName(track.Path);
            }
            else
            {
                State.Strips[i].HasTrack = false;
            }
        }

        // The project says nothing about faders (the physical console is the truth), but a fresh launch
        // starts from the original default.
        foreach (StripState strip in State.Strips)
        {
            strip.Fader = 0.8f;
            strip.Mute = false;
            strip.Solo = false;
            strip.Throw = false;
        }

        State.MasterFader = 0.8f;
        State.Page = ConsolePage.Mix;
        Engine.Pause();
        Engine.Seek(0);
        _masterFader = 0.8f;
        _bpm = State.Bpm;
        _loop = State.Loop;
        _delaySync = State.DelaySync;
        _projectPath = path;
        Title = string.IsNullOrWhiteSpace(project.Title)
            ? Path.GetFileNameWithoutExtension(path).ToUpperInvariant()
            : project.Title;
        _dirty = false;
        _settings.LastProjectFolder = Path.GetDirectoryName(path);
        string detail = $"{loaded.Count} stems · {FormatClock(Engine.Duration)}";
        SettingsService.AddRecent(_settings, path, Title, detail);
        SettingsService.Save(_settings);
        RefreshRecentList();
        RebuildWaveform();
        ApplySnapshot();
        RefreshAllUi();
        RefreshPage();
        RefreshLeds();
        IsPlaying = false;
        OnPropertyChanged(nameof(ProjectFileLabel));
        OnPropertyChanged(nameof(SavedState));
        OnPropertyChanged(nameof(StemSummary));
        OnPropertyChanged(nameof(BpmText));
        OnPropertyChanged(nameof(Loop));
        OnPropertyChanged(nameof(DelaySync));
        Notice = missing.Count + errors.Count == 0
            ? $"Opened {Path.GetFileName(path)}"
            : $"Opened with {missing.Count + errors.Count} missing file(s)";

        if (missing.Count > 0)
        {
            MessageBox.Show("These stems could not be found:\n\n" + string.Join("\n", missing),
                "Missing stems", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else if (errors.Count > 0)
        {
            MessageBox.Show(string.Join("\n", errors), "Some stems could not be loaded",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void ToggleLibrary() => IsLibraryOpen = !IsLibraryOpen;

    public void OpenLibraryDialog()
    {
        string initial = _libraryPath.Length > 0 ? Path.GetDirectoryName(_libraryPath) ?? string.Empty : string.Empty;
        if (!Directory.Exists(initial) && !string.IsNullOrWhiteSpace(_settings.LastLibraryPath))
        {
            initial = Path.GetDirectoryName(_settings.LastLibraryPath) ?? string.Empty;
        }

        if (!Directory.Exists(initial))
        {
            initial = _settings.LastStemFolder ?? string.Empty;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Open a Dub Machine Mix library",
            Filter = "Dub Machine Mix library (*.dubset)|*.dubset|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(initial) ? initial : string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            OpenLibrary(dialog.FileName);
        }
    }

    public void OpenLibrary(string path)
    {
        if (!TryOpenLibrary(path, showErrors: true))
        {
            return;
        }

        IsLibraryOpen = true;
        Notice = $"Library · {Path.GetFileName(_libraryPath)} · {LibrarySongs.Count} songs";
    }

    /// <summary>Loads the legacy "Dub Machine Mix Library 2" file without touching the playing session.</summary>
    private bool TryOpenLibrary(string path, bool showErrors)
    {
        LegacyLibrary library;
        try
        {
            library = LegacyLibrary.Load(path);
        }
        catch (Exception error)
        {
            if (showErrors)
            {
                Notice = $"Could not open library: {error.Message}";
                MessageBox.Show(error.Message, "Could not open the library", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            return false;
        }

        _library = library;
        _libraryPath = Path.GetFullPath(path);
        _currentLibraryEntry = null;
        _settings.LastLibraryPath = _libraryPath;
        SettingsService.Save(_settings);
        RefreshLibrarySongs();
        return true;
    }

    private void RefreshLibrarySongs()
    {
        LegacyLibraryEntry? previous = _selectedLibrarySong?.Entry;
        LibrarySongs.Clear();
        if (_library is not null)
        {
            int number = 1;
            foreach (LegacyLibraryEntry entry in _library.Entries)
            {
                LibrarySongs.Add(new LibrarySongViewModel(entry, number++));
            }
        }

        LibrarySongViewModel? match = previous is null
            ? null
            : LibrarySongs.FirstOrDefault(song => ReferenceEquals(song.Entry, previous));
        SelectedLibrarySong = match;
        OnPropertyChanged(nameof(HasLibrary));
        OnPropertyChanged(nameof(LibraryTitle));
        OnPropertyChanged(nameof(LibrarySummary));
        OnPropertyChanged(nameof(LibraryEmptyText));
        OnPropertyChanged(nameof(ShowLibraryEmpty));
    }

    public void SaveLibrary()
    {
        if (_library is null)
        {
            Notice = "No library open";
            return;
        }

        Notice = TrySaveLibrary(out string? error)
            ? $"Library saved · {Path.GetFileName(_libraryPath)}"
            : $"Could not save library: {error}";
    }

    private bool TrySaveLibrary(out string? error)
    {
        error = null;
        if (_library is null || string.IsNullOrWhiteSpace(_libraryPath))
        {
            return true;
        }

        try
        {
            _library.Save(_libraryPath);
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public void AddLibrarySongsDialog()
    {
        if (_library is null)
        {
            OpenLibraryDialog();
            return;
        }

        string initial = Path.GetDirectoryName(_libraryPath) ?? string.Empty;
        var dialog = new OpenFileDialog
        {
            Title = "Add songs to the library",
            Filter = "Audio files (*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a)|*.wav;*.mp3;*.aif;*.aiff;*.flac;*.m4a|All files (*.*)|*.*",
            Multiselect = true,
            InitialDirectory = Directory.Exists(initial) ? initial : string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            AddLibrarySongs(dialog.FileNames);
        }
    }

    public void AddLibrarySongs(IEnumerable<string> files)
    {
        if (_library is null)
        {
            return;
        }

        int added = 0;
        foreach (string file in files.Where(File.Exists))
        {
            string full = Path.GetFullPath(file);
            if (_library.Entries.Any(entry =>
                    string.Equals(entry.SourcePath, full, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _library.Entries.Add(new LegacyLibraryEntry
            {
                SourcePath = full,
                StemsFolder = string.Empty,
                Flag = 1,
                Duration = SongProbe.DurationSeconds(full),
            });
            added++;
        }

        if (added == 0)
        {
            Notice = "No new songs added";
            return;
        }

        RefreshLibrarySongs();
        Notice = TrySaveLibrary(out string? error)
            ? $"Added {added} song{(added == 1 ? "" : "s")} to the library"
            : $"Added to the list but could not save: {error}";
    }

    public void LoadSelectedLibrarySong()
    {
        if (_selectedLibrarySong is not { } song)
        {
            Notice = "Select a song in the library first";
            return;
        }

        if (!song.HasStems)
        {
            Notice = song.SourceExists
                ? $"{song.Title} has no stems yet · use SPLIT SONG"
                : $"Source file missing: {song.Entry.SourceFileName}";
            return;
        }

        _ = LoadLibrarySongAsync(song, confirm: true, autoPlay: false);
    }

    private async Task LoadLibrarySongAsync(LibrarySongViewModel song, bool confirm, bool autoPlay)
    {
        LegacyLibraryEntry entry = song.Entry;
        if (!entry.HasStems)
        {
            return;
        }

        if (confirm && !ConfirmDiscardChanges())
        {
            return;
        }

        if (_disposed)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        CancellationToken token = _loadCts.Token;
        Mouse.OverrideCursor = Cursors.Wait;
        StopPlayback();
        Notice = autoPlay ? $"Next song · {entry.Title}…" : $"Loading {entry.Title}…";

        try
        {
            IReadOnlyList<StemTrack> loaded = await Task.Run(() =>
            {
                var tracks = new List<StemTrack>(StemKinds.All.Count);
                foreach (LegacyStem stem in entry.ResolveStems().OrderBy(item => item.Kind.StripIndex()))
                {
                    token.ThrowIfCancellationRequested();
                    tracks.Add(StemLoader.Load(stem.Path, stem.Kind.Label(), stem.Kind.StripIndex(),
                        Engine.SampleRate, token));
                }

                return tracks;
            }, token);

            if (_disposed)
            {
                return;
            }

            token.ThrowIfCancellationRequested();
            bool loopPreference = _loop;
            ResetSession();
            _loop = loopPreference;
            State.Loop = loopPreference;
            OnPropertyChanged(nameof(Loop));
            foreach (StemTrack track in loaded)
            {
                StripViewModel view = Strips[track.Strip];
                view.Track = track;
                State.Strips[track.Strip].HasTrack = true;
                State.Strips[track.Strip].FileName = Path.GetFileName(track.Path);
                State.Strips[track.Strip].Name = track.Name;
                State.Strips[track.Strip].Fader = 0.8f;
            }

            Engine.SetTracks(loaded);
            State.NotifyChanged();
            ApplySnapshot();
            RebuildWaveform();
            RefreshAllUi();
            RefreshLeds();
            IsPlaying = false;
            _poolSource = Path.GetFullPath(entry.SourcePath);
            _projectPath = string.Empty;
            Title = entry.DisplayTitle;
            _currentLibraryEntry = entry;
            MarkDirty();
            SettingsService.Save(_settings);
            OnPropertyChanged(nameof(ProjectFileLabel));
            OnPropertyChanged(nameof(StemSummary));
            Notice = autoPlay ? $"Next song · {entry.DisplayTitle}" : $"Loaded from library · {entry.DisplayTitle}";
            if (autoPlay && Engine.HasTracks)
            {
                Engine.Play();
                IsPlaying = Engine.IsPlaying;
            }
        }
        catch (OperationCanceledException)
        {
            // Another load or a new session replaced this one.
        }
        catch (Exception error)
        {
            if (!_disposed)
            {
                Notice = $"Could not load {entry.Title}: {error.Message}";
                MessageBox.Show($"Could not load the stems for {entry.DisplayTitle}.\n\n{error.Message}",
                    "DubStemMix", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>At the end of a non-looping library song, plays the next prepared entry in list order.</summary>
    private void AutoAdvanceLibrary()
    {
        if (_library is null || _currentLibraryEntry is null || _loop)
        {
            return;
        }

        int index = _library.Entries.IndexOf(_currentLibraryEntry);
        if (index < 0)
        {
            return;
        }

        LegacyLibraryEntry? next = _library.NextPrepared(index);
        if (next is null)
        {
            return;
        }

        LibrarySongViewModel? song = LibrarySongs.FirstOrDefault(item => ReferenceEquals(item.Entry, next));
        if (song is not { CanLoad: true })
        {
            RefreshLibrarySongs();
            song = LibrarySongs.FirstOrDefault(item => ReferenceEquals(item.Entry, next));
        }

        if (song is { CanLoad: true })
        {
            _ = LoadLibrarySongAsync(song, confirm: false, autoPlay: true);
        }
    }

    private void MoveLibrarySong(LibrarySongViewModel? song, int delta)
    {
        song ??= _selectedLibrarySong;
        if (_library is null || song is null)
        {
            return;
        }

        int index = _library.Entries.IndexOf(song.Entry);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _library.Entries.Count)
        {
            return;
        }

        (_library.Entries[index], _library.Entries[target]) = (_library.Entries[target], _library.Entries[index]);
        LegacyLibraryEntry entry = song.Entry;
        RefreshLibrarySongs();
        SelectedLibrarySong = LibrarySongs.FirstOrDefault(item => ReferenceEquals(item.Entry, entry));
        Notice = TrySaveLibrary(out string? error)
            ? $"{entry.DisplayTitle} · position {target + 1}"
            : $"Could not save library: {error}";
    }

    public void NewProject()
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        ResetSession();
        _projectPath = string.Empty;
        Title = "UNTITLED SESSION";
        _dirty = false;
        OnPropertyChanged(nameof(ProjectFileLabel));
        OnPropertyChanged(nameof(SavedState));
        Notice = "New session";
    }

    public void SaveProject() => SaveProject(saveAs: false);

    public void SaveProjectAs() => SaveProject(saveAs: true);

    private bool SaveProject(bool saveAs)
    {
        string path = _projectPath;
        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save the DubStemMix project",
                Filter = "DubStemMix project (*.dubstem)|*.dubstem",
                DefaultExt = Project.FileExtension,
                AddExtension = true,
                FileName = string.IsNullOrEmpty(path) ? "session.dubstem" : Path.GetFileName(path),
                InitialDirectory = Directory.Exists(_settings.LastProjectFolder ?? string.Empty)
                    ? _settings.LastProjectFolder
                    : string.Empty,
            };
            if (dialog.ShowDialog() != true)
            {
                return false;
            }

            path = dialog.FileName;
        }

        try
        {
            if (Title == "UNTITLED SESSION")
            {
                Title = Path.GetFileNameWithoutExtension(path).ToUpperInvariant();
            }

            Project project = BuildProject(path);
            project.Save(path);
            _projectPath = path;
            _dirty = false;
            _settings.LastProjectFolder = Path.GetDirectoryName(path);
            string detail = $"{Engine.Tracks.Count} stems · {FormatClock(Engine.Duration)}";
            SettingsService.AddRecent(_settings, path, Title, detail);
            SettingsService.Save(_settings);
            RefreshRecentList();
            OnPropertyChanged(nameof(ProjectFileLabel));
            OnPropertyChanged(nameof(SavedState));
            Notice = $"Saved · {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception error)
        {
            Notice = $"Could not save: {error.Message}";
            MessageBox.Show(error.Message, "Could not save the project", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private Project BuildProject(string documentPath)
    {
        var project = new Project
        {
            Title = Title,
            Duration = Engine.Duration,
            Bpm = State.Bpm,
            DelaySync = State.DelaySync,
            Loop = State.Loop,
            ReverbModel = State.Buses[1].Model,
            Bus3Model = State.Buses[2].Model,
            StripNames = [],
            Keep = [],
            BusSends = [],
        };

        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            project.SetFx(parameter, State.GetFx(parameter));
        }

        foreach (StripState strip in State.Strips)
        {
            project.StripNames[strip.Index.ToString(CultureInfo.InvariantCulture)] = strip.Name;
            if (strip.Keep)
            {
                project.Keep.Add(strip.Index);
            }
        }

        foreach (BusState bus in State.Buses)
        {
            if (bus.SendTo is { } target)
            {
                project.BusSends[bus.Bus.Key()] = target.Key();
            }
        }

        foreach (StemTrack track in Engine.Tracks.OrderBy(track => track.Strip))
        {
            project.Stems.Add(new Project.StemEntry
            {
                File = new FileReference(track.Path, documentPath),
                Strip = track.Strip,
            });
        }

        if (!string.IsNullOrWhiteSpace(_poolSource))
        {
            project.Pool.Add(new FileReference(_poolSource, documentPath));
        }

        return project;
    }

    public bool ConfirmClose()
    {
        if (_confirming)
        {
            return false;
        }

        _confirming = true;
        try
        {
            return ConfirmDiscardChanges();
        }
        finally
        {
            _confirming = false;
        }
    }

    public void Shutdown()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loadCts?.Cancel();
        _separationCts?.Cancel();
        _timer.Stop();
        _meterTimer.Stop();
        if (_recorder.IsRecording)
        {
            _recorder.Stop();
        }

        _recorder.Dispose();
        _midi.Dispose();
        _audio.Dispose();
        Engine.Dispose();
        SettingsService.Save(_settings);
    }

    public void Dispose() => Shutdown();

    private bool ConfirmDiscardChanges()
    {
        if (!_dirty)
        {
            return true;
        }

        MessageBoxResult result = MessageBox.Show(
            "This session has unsaved changes. Do you want to save them first?",
            "DubStemMix", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => SaveProject(saveAs: false),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void ResetSession()
    {
        _sessionRevision++;
        _loadCts?.Cancel();
        _poolSource = string.Empty;
        _currentLibraryEntry = null;
        Engine.ClearTracks();
        Engine.Pause();
        Engine.Seek(0);
        Engine.ClearEffects();
        State.ResetFactory();
        State.Page = ConsolePage.Mix;
        State.MasterFader = 0.8f;
        State.Bpm = 120;
        State.Loop = true;
        State.DelaySync = false;
        foreach (StripState strip in State.Strips)
        {
            strip.HasTrack = false;
            strip.FileName = string.Empty;
            strip.Name = $"STRIP {strip.Index + 1}";
            strip.Fader = 0.8f;
        }

        foreach (StripViewModel strip in Strips)
        {
            strip.Track = null;
        }

        _masterFader = 0.8;
        _bpm = 120;
        _loop = true;
        _delaySync = false;
        _selectedStrip = -1;
        foreach (StripViewModel strip in Strips)
        {
            strip.IsSelected = false;
        }

        Peaks = [];
        _dirty = false;
        IsPlaying = false;
        State.NotifyChanged();
        ApplySnapshot();
        RefreshAllUi();
        RefreshPage();
        RefreshLeds();
        OnPropertyChanged(nameof(MasterFader));
        OnPropertyChanged(nameof(MasterFaderText));
        OnPropertyChanged(nameof(BpmText));
        OnPropertyChanged(nameof(Loop));
        OnPropertyChanged(nameof(DelaySync));
        OnPropertyChanged(nameof(StemSummary));
        OnPropertyChanged(nameof(DurationText));
    }

    private void OnMidiEvent(SurfaceEvent surfaceEvent) => Dispatch(() =>
    {
        if (_disposed)
        {
            return;
        }

        bool persisted = surfaceEvent.Kind == SurfaceEventKind.Knob
                         && Controller.KnobParameter(surfaceEvent.Strip, surfaceEvent.Row) is not null;
        Controller.Handle(surfaceEvent);
        if (persisted)
        {
            MarkDirty();
        }
    });

    private void OnSurfaceChanged()
    {
        if (_disposed)
        {
            return;
        }

        ApplySnapshot();
        RefreshAllUi();
        ApplyGestures();
        OnPropertyChanged(nameof(Dropping));
        OnPropertyChanged(nameof(Holding));
        OnPropertyChanged(nameof(TapeStopping));
    }

    private void ApplyGestures()
    {
        Engine.SetEffectGestures(Controller.Holding, Controller.Doubling, Controller.TapeStopping,
            Controller.FxOnly);
        Engine.TriggerSiren(Controller.SirenGate || Controller.SirenRise, Controller.SirenRise);
        if (Controller.SyndrumRoll != _lastRoll)
        {
            _lastRoll = Controller.SyndrumRoll;
            Engine.SetSyndrumRoll(_lastRoll);
        }

        bool hit = Controller.InstrumentGestures.Contains(InstrumentGesture.Hit);
        if (hit && !_hitHeld)
        {
            Engine.TriggerSyndrum();
        }

        _hitHeld = hit;
    }

    public void AfterUiEdit(bool refreshLeds = false, bool markDirty = true)
    {
        if (_disposed)
        {
            return;
        }

        State.NotifyChanged();
        ApplySnapshot();
        RefreshAllUi();
        ApplyGestures();
        if (markDirty)
        {
            MarkDirty();
        }

        if (refreshLeds)
        {
            RefreshLeds();
        }
    }

    private void MarkDirty()
    {
        _sessionRevision++;
        if (_dirty)
        {
            return;
        }

        _dirty = true;
        OnPropertyChanged(nameof(SavedState));
    }

    private void ApplySnapshot() => Engine.SetSnapshot(State.ToSnapshot());

    private void RefreshAllUi()
    {
        foreach (StripViewModel strip in Strips)
        {
            strip.Refresh();
            strip.RefreshKnobs();
        }

        RefreshBuses();
        RefreshMaster();
        OnPropertyChanged(nameof(StemSummary));
        OnPropertyChanged(nameof(HasStems));
        OnPropertyChanged(nameof(ProjectFileLabel));
    }

    private void RefreshPage()
    {
        OnPropertyChanged(nameof(IsMixPage));
        OnPropertyChanged(nameof(IsFxPage));
        OnPropertyChanged(nameof(IsMasterPage));
        foreach (StripViewModel strip in Strips)
        {
            strip.ApplyPage();
        }

        RefreshAllUi();
        RefreshLeds();
    }

    private void RefreshBuses()
    {
        if (Buses.Count < 3)
        {
            return;
        }

        MixSnapshot snapshot = Snapshot;
        double delayNorm = State.GetFx(FXParameter.delayTime);
        double seconds = FXParameter.delayTime.Value(delayNorm);
        string division = string.Empty;
        if (State.DelaySync)
        {
            string[] labels = ["1/16", "1/8", "1/8.", "1/4", "1/4.", "1/2"];
            int index = Math.Clamp((int)(delayNorm * labels.Length), 0, labels.Length - 1);
            division = labels[index] + " · ";
            seconds = 60.0 / Math.Clamp(State.Bpm, 30, 300) * new[] { 0.25, 0.5, 0.75, 1.0, 1.5, 2.0 }[index];
        }

        Buses[0].ModelLabel = "DUB DELAY";
        Buses[0].Info = $"{division}{Math.Round(seconds * 1000)} ms · FB {Math.Round(FXParameter.delayFeedback.Value(State.GetFx(FXParameter.delayFeedback)) * 100)} %";
        Buses[0].ReturnText = FXParameter.delayReturn.Display(State.GetFx(FXParameter.delayReturn));
        Buses[0].Level = Engine.BusPeaks[0];

        Buses[1].ModelLabel = State.Buses[1].Model == "spring" ? "SPRING" : "PLATE";
        Buses[1].Info = $"decay {Math.Round(State.GetFx(FXParameter.reverbDecay) * 100)} % · damp {Math.Round(State.GetFx(FXParameter.reverbDamping) * 100)} %";
        Buses[1].ReturnText = FXParameter.reverbReturn.Display(State.GetFx(FXParameter.reverbReturn));
        Buses[1].Level = Engine.BusPeaks[1];

        Buses[2].ModelLabel = State.Buses[2].Model == "flanger" ? "FLANGER" : "BI-PHASER";
        Buses[2].Info = $"{FXParameter.phaserRate.Value(State.GetFx(FXParameter.phaserRate)):0.00} Hz · depth {Math.Round(State.GetFx(FXParameter.phaserDepth) * 100)} %";
        Buses[2].ReturnText = FXParameter.phaserReturn.Display(State.GetFx(FXParameter.phaserReturn));
        Buses[2].Level = Engine.BusPeaks[2];
    }

    private void RefreshMaster()
    {
        _updating = true;
        try
        {
            MasterFader = State.MasterFader;
            _masterFader = State.MasterFader;
            OnPropertyChanged(nameof(MasterFader));
            OnPropertyChanged(nameof(MasterFaderText));
            MasterFooter = State.LimiterOn ? "LIMITER ON" : "LIMITER OFF";
        }
        finally
        {
            _updating = false;
        }
    }

    private void RefreshMeters()
    {
        if (_disposed)
        {
            return;
        }

        foreach (StripViewModel strip in Strips)
        {
            strip.RefreshMeters();
        }

        RefreshBuses();
        MasterLevel = Engine.MasterPeakL;
        MasterLevelR = Engine.MasterPeakR;
        OnPropertyChanged(nameof(MasterLevelText));
        OnPropertyChanged(nameof(MasterLevelRText));
        GainReduction = Engine.GainReductionDb;
        Engine.ResetGainReduction();
        _tick++;
        if (_tick % 12 == 0)
        {
            DspText = $"DSP {Engine.CpuLoad * 100:0}% · {Engine.Tracks.Count} stems";
        }
    }

    private void Tick()
    {
        if (_disposed)
        {
            return;
        }

        bool playing = Engine.IsPlaying;
        if (playing != IsPlaying)
        {
            IsPlaying = playing;
        }

        UpdateClock();
        int loaded = Engine.Tracks.Count;
        if (loaded != _lastStemCount)
        {
            _lastStemCount = loaded;
            OnPropertyChanged(nameof(StemSummary));
        }
    }

    private int _lastStemCount;

    private void UpdateClock()
    {
        double duration = Engine.Duration;
        double position = Math.Clamp(Engine.Position, 0, Math.Max(0, duration));
        PositionText = FormatClock(position, tenths: true);
        DurationText = FormatClock(duration);
        RemainingText = "−" + FormatClock(Math.Max(0, duration - position));
        Progress = duration <= 0 ? 0 : Math.Clamp(position / duration, 0, 1);
    }

    private void RebuildWaveform()
    {
        IReadOnlyList<StemTrack> tracks = Engine.Tracks;
        if (tracks.Count == 0)
        {
            Peaks = [];
            UpdateClock();
            return;
        }

        const int buckets = 900;
        const int samplesPerBucket = 24;
        long frames = tracks.Max(track => (long)track.Frames);
        var peaks = new float[buckets];
        float maximum = 0;
        for (int bucket = 0; bucket < buckets; bucket++)
        {
            long start = bucket * frames / buckets;
            long end = (bucket + 1) * frames / buckets;
            long span = Math.Max(1, end - start);
            float peak = 0;
            for (int sample = 0; sample < samplesPerBucket; sample++)
            {
                long frame = start + sample * span / samplesPerBucket;
                foreach (StemTrack track in tracks)
                {
                    track.ReadFrame(frame, out float left, out float right);
                    peak = MathF.Max(peak, MathF.Max(MathF.Abs(left), MathF.Abs(right)));
                }
            }

            peaks[bucket] = peak;
            maximum = MathF.Max(maximum, peak);
        }

        if (maximum > 0.0001f)
        {
            for (int i = 0; i < peaks.Length; i++)
            {
                peaks[i] = Math.Clamp(peaks[i] / maximum, 0, 1);
            }
        }

        Peaks = peaks;
        UpdateClock();
    }

    private void UpdateMidiStatus()
    {
        bool connected = _midi.Connected;
        MidiConnected = connected;
        MidiStatus = connected ? "MIDIMIX connected" : "MIDIMIX not found";
        MidiDetail = connected
            ? $"{ControllerProfile.MidiMix.Name} · LEDs {(_midi.LedsConnected ? "on" : "off")}"
            : "Plug the Akai MIDI Mix into USB";
        OnPropertyChanged(nameof(MidiConnected));
    }

    private void UpdateAudioStatus()
    {
        AudioOnline = _audio.Backend != "off";
        AudioName = _audio.Error is null ? _audio.DeviceName : $"{_audio.DeviceName} (fallback)";
        AudioDetail = _audio.Backend == "off"
            ? $"Audio offline · {_audio.Error}"
            : $"{Engine.SampleRate / 1000.0:0.#} kHz · {_audio.Backend} · {_audio.BufferFrames} buf · {_audio.LatencyMilliseconds} ms";
        OnPropertyChanged(nameof(AudioName));
        OnPropertyChanged(nameof(AudioDetail));
        OnPropertyChanged(nameof(AudioOnline));
    }

    private void UpdateInputStatus()
    {
        bool isDefault = string.IsNullOrWhiteSpace(_inputDeviceId)
                         || _inputDeviceId == AudioDeviceCatalog.DefaultId;
        InputName = isDefault || string.IsNullOrWhiteSpace(_inputDeviceName)
            ? "System default"
            : _inputDeviceName;
        string backend = _inputDeviceId.StartsWith(AudioDeviceIds.WinMmInputPrefix, StringComparison.Ordinal)
            ? "WinMM"
            : "WASAPI shared";
        InputDetail = $"{backend} · monitor in AUDIO";
    }

    public void OpenAudioSettings()
    {
        var current = new AudioSettingsSelection(
            _outputDeviceId, _outputDeviceName, _inputDeviceId, _inputDeviceName, _bufferFrames);
        var window = new SettingsWindow(current, Engine.SampleRate);
        if (Application.Current?.MainWindow is { } owner && !ReferenceEquals(owner, window))
        {
            window.Owner = owner;
        }

        if (window.ShowDialog() == true && window.Result is { } result)
        {
            ApplyAudioSettings(result);
        }
    }

    public void ApplyAudioSettings(AudioSettingsSelection result)
    {
        int frames = AudioBufferOptions.Normalize(result.BufferFrames);
        bool outputChanged = !string.Equals(_outputDeviceId, result.OutputDeviceId, StringComparison.Ordinal)
                             || frames != _bufferFrames;
        bool inputChanged = !string.Equals(_inputDeviceId, result.InputDeviceId, StringComparison.Ordinal);

        _outputDeviceId = string.IsNullOrWhiteSpace(result.OutputDeviceId)
            ? AudioDeviceCatalog.DefaultId
            : result.OutputDeviceId;
        _outputDeviceName = string.IsNullOrWhiteSpace(result.OutputDeviceName)
            ? "System default"
            : result.OutputDeviceName;
        _inputDeviceId = string.IsNullOrWhiteSpace(result.InputDeviceId)
            ? AudioDeviceCatalog.DefaultId
            : result.InputDeviceId;
        _inputDeviceName = string.IsNullOrWhiteSpace(result.InputDeviceName)
            ? "System default"
            : result.InputDeviceName;
        _bufferFrames = frames;
        _settings.OutputDeviceId = _outputDeviceId;
        _settings.OutputDeviceName = _outputDeviceName;
        _settings.InputDeviceId = _inputDeviceId;
        _settings.InputDeviceName = _inputDeviceName;
        _settings.AudioBufferFrames = _bufferFrames;
        SettingsService.Save(_settings);

        if (inputChanged)
        {
            UpdateInputStatus();
        }

        if (outputChanged)
        {
            if (Engine.IsPlaying)
            {
                Engine.Pause();
                IsPlaying = false;
            }

            _audio.Dispose();
            _audio.Start(Engine, AudioOutputService.ProbeDefaultDevice(),
                new AudioOutputRequest(_outputDeviceId, _outputDeviceName, _bufferFrames));
            UpdateAudioStatus();
            Notice = _audio.Backend == "off"
                ? $"Audio offline · {_audio.Error}"
                : $"Audio output · {_audio.DeviceName} · {_audio.Backend} · {_bufferFrames} frames";
        }
        else if (inputChanged)
        {
            Notice = $"Input device · {InputName}";
        }
        else
        {
            Notice = "Audio settings saved";
        }
    }

    private void RefreshLeds()
    {
        if (_midi.LedsConnected)
        {
            _midi.RefreshLeds(Controller);
        }
    }

    private void RefreshRecentList()
    {
        RecentProjects.Clear();
        foreach (RecentProject project in _settings.RecentProjects.Take(4))
        {
            RecentProjects.Add(project);
        }

        OnPropertyChanged(nameof(HasRecentProjects));
    }

    private void BuildCommands()
    {
        PlayPauseCommand = new RelayCommand(TogglePlay);
        StopCommand = new RelayCommand(StopPlayback);
        LoopCommand = new RelayCommand(ToggleLoop);
        OpenCommand = new RelayCommand(OpenProjectDialog);
        SaveCommand = new RelayCommand(() => SaveProject(false));
        SaveAsCommand = new RelayCommand(() => SaveProject(true));
        NewCommand = new RelayCommand(NewProject);
        RecordCommand = new RelayCommand(ToggleRecord);
        PageCommand = new RelayCommand(parameter => SetPage(parameter as string ?? "mix"));
        PanicCommand = new RelayCommand(Panic);
        RewindCommand = new RelayCommand(Rewind);
        ClearSoloCommand = new RelayCommand(ClearSolo);
        TapCommand = new RelayCommand(TapTempo);
        BpmUpCommand = new RelayCommand(() => AdjustBpm(1));
        BpmDownCommand = new RelayCommand(() => AdjustBpm(-1));
        DelaySyncCommand = new RelayCommand(ToggleDelaySync);
        OpenRecentCommand = new RelayCommand(parameter =>
        {
            if (parameter is string path)
            {
                OpenProject(path);
            }
        });
        LoadStemCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out int strip))
            {
                LoadStemDialog(strip);
            }
        });
        ClearStemCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out int strip))
            {
                ClearStrip(strip);
            }
        });
        RenameStemCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out int strip))
            {
                RenameStrip(strip);
            }
        });
        SplitSongCommand = new RelayCommand(SplitSongDialog, () => CanSplit);
        CancelSeparationCommand = new RelayCommand(CancelSeparation, () => SeparationActive);
        OpenLibraryCommand = new RelayCommand(OpenLibraryDialog);
        ToggleLibraryCommand = new RelayCommand(ToggleLibrary);
        CloseLibraryCommand = new RelayCommand(() => IsLibraryOpen = false);
        AddLibrarySongsCommand = new RelayCommand(AddLibrarySongsDialog);
        SaveLibraryCommand = new RelayCommand(SaveLibrary);
        LoadLibrarySongCommand = new RelayCommand(LoadSelectedLibrarySong,
            () => SelectedLibrarySong is { CanLoad: true });
        SplitLibrarySongCommand = new RelayCommand(SplitSelectedLibrarySong,
            () => CanSplit && SelectedLibrarySong is { CanSplit: true });
        MoveLibrarySongUpCommand = new RelayCommand(
            parameter => MoveLibrarySong(parameter as LibrarySongViewModel, -1));
        MoveLibrarySongDownCommand = new RelayCommand(
            parameter => MoveLibrarySong(parameter as LibrarySongViewModel, 1));
        OpenAudioSettingsCommand = new RelayCommand(OpenAudioSettings);
    }

    private void Dispatch(Action action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else if (!dispatcher.HasShutdownStarted)
        {
            dispatcher.BeginInvoke(action);
        }
    }

    private static string FormatClock(double seconds, bool tenths = false)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return tenths ? "0:00.0" : "0:00";
        }

        TimeSpan time = TimeSpan.FromSeconds(seconds);
        string minutes = ((int)time.TotalMinutes).ToString(CultureInfo.InvariantCulture);
        string rest = time.Seconds.ToString("00", CultureInfo.InvariantCulture);
        return tenths
            ? $"{minutes}:{rest}.{time.Milliseconds / 100}"
            : $"{minutes}:{rest}";
    }

    private static string MasterPeakText(double peak) => peak < 0.0001
        ? "−∞"
        : (20 * Math.Log10(peak)).ToString("0.0", CultureInfo.InvariantCulture);

    private static int NextFreeStrip(List<StemTrack> loaded, int from)
    {
        for (int i = Math.Max(0, from); i < 6; i++)
        {
            if (loaded.All(track => track.Strip != i))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Sanitize(string value)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string clean = new(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return clean.Trim().TrimEnd('.');
    }
}
