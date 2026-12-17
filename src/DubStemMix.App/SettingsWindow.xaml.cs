using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DubStemMix.App.Services;
using DubStemMix.Core.Audio;

namespace DubStemMix.App;

/// <summary>Audio output/input/buffer picker with a live level meter for the chosen input device.</summary>
public partial class SettingsWindow : Window, IDisposable
{
    private readonly int _sampleRate;
    private readonly AudioInputMonitor _monitor = new();
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<AudioDeviceOption> _outputs = [];
    private IReadOnlyList<AudioDeviceOption> _inputs = [];
    private int _bufferFrames;
    private double _displayPeak;
    private bool _refreshing;

    public SettingsWindow(AudioSettingsSelection current, int sampleRate)
    {
        _sampleRate = sampleRate <= 0 ? 48000 : sampleRate;
        _bufferFrames = AudioBufferOptions.Normalize(current.BufferFrames);
        InitializeComponent();

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _timer.Tick += (_, _) => UpdateInputMeter();

        RefreshDevices(current.OutputDeviceId, current.InputDeviceId);
        SelectBuffer(_bufferFrames);
    }

    public AudioSettingsSelection? Result { get; private set; }

    private void RefreshDevices(string? outputId, string? inputId)
    {
        _refreshing = true;
        try
        {
            _outputs = AudioDeviceCatalog.Outputs();
            _inputs = AudioDeviceCatalog.Inputs();
            OutputList.ItemsSource = _outputs;
            InputList.ItemsSource = _inputs;
            OutputList.SelectedItem = _outputs.FirstOrDefault(option => option.Id == outputId) ?? _outputs[0];
            InputList.SelectedItem = _inputs.FirstOrDefault(option => option.Id == inputId) ?? _inputs[0];
        }
        finally
        {
            _refreshing = false;
        }

        StatusText.Text = $"{_outputs.Count} output option{(_outputs.Count == 1 ? "" : "s")} · " +
                          $"{_inputs.Count} input option{(_inputs.Count == 1 ? "" : "s")}";
        RestartMonitor();
    }

    private void SelectBuffer(int frames)
    {
        _bufferFrames = AudioBufferOptions.Normalize(frames);
        Buffer256.IsChecked = _bufferFrames == 256;
        Buffer512.IsChecked = _bufferFrames == 512;
        Buffer1024.IsChecked = _bufferFrames == 1024;
        double milliseconds = AudioBufferOptions.Milliseconds(_bufferFrames, _sampleRate);
        BufferHint.Text = $"{_bufferFrames} frames · {milliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} ms at " +
                          $"{(_sampleRate / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} kHz";
    }

    private void RestartMonitor()
    {
        _displayPeak = 0;
        AudioDeviceOption? input = InputList.SelectedItem as AudioDeviceOption;
        _monitor.Start(input?.Id ?? AudioDeviceCatalog.DefaultId);
        UpdateInputError();
    }

    private void UpdateInputError()
    {
        string? error = _monitor.Error;
        InputErrorText.Text = error is null ? string.Empty : $"Input monitor: {error}";
        InputErrorText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateInputMeter()
    {
        double raw = _monitor.TakePeak();
        _displayPeak = Math.Max(raw, _displayPeak * 0.80);
        if (_displayPeak < 0.00001)
        {
            _displayPeak = 0;
        }

        InputMeter.Value = Math.Clamp(_displayPeak, 0, 1);
        InputLevelText.Text = _displayPeak < 0.0001
            ? "−∞ dBFS"
            : $"{20 * Math.Log10(_displayPeak):0.0} dBFS";
        UpdateInputError();
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _timer.Start();
        RestartMonitor();
    }

    private void OnWindowClosed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        _timer.Stop();
        _monitor.Dispose();
        GC.SuppressFinalize(this);
    }

    private void OnOutputSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || OutputList.SelectedItem is not AudioDeviceOption option)
        {
            return;
        }

        StatusText.Text = $"Output · {option.DisplayName}";
    }

    private void OnInputSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || InputList.SelectedItem is not AudioDeviceOption option)
        {
            return;
        }

        StatusText.Text = $"Input · {option.DisplayName}";
        RestartMonitor();
    }

    private void OnBufferClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out int frames))
        {
            SelectBuffer(frames);
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        string? outputId = (OutputList.SelectedItem as AudioDeviceOption)?.Id;
        string? inputId = (InputList.SelectedItem as AudioDeviceOption)?.Id;
        RefreshDevices(outputId, inputId);
        SelectBuffer(_bufferFrames);
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        AudioDeviceOption output = OutputList.SelectedItem as AudioDeviceOption ?? _outputs[0];
        AudioDeviceOption input = InputList.SelectedItem as AudioDeviceOption ?? _inputs[0];
        Result = new AudioSettingsSelection(output.Id, output.Name, input.Id, input.Name, _bufferFrames);
        DialogResult = true;
    }
}
