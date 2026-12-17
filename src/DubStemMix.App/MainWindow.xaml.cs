using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using DubStemMix.App.ViewModels;

namespace DubStemMix.App;

/// <summary>The console window. It owns the view model and forwards window-level gestures to it.</summary>
public partial class MainWindow : Window, IDisposable
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeLegacy = 19;

    private readonly MainViewModel _viewModel;
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        SourceInitialized += (_, _) => ApplyDarkTitleBar();
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            int enabled = 1;
            if (DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            {
                int fallback = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
                _ = fallback;
            }
        }
        catch (DllNotFoundException)
        {
            // Older Windows builds keep the system title bar colour.
        }
        catch (EntryPointNotFoundException)
        {
            // Same: the console itself is already dark.
        }
    }

    private void OnSeekRequested(double fraction) => _viewModel.SeekFraction(fraction);

    /// <summary>Opens a project passed on the command line, e.g. a .dubstem double-click.</summary>
    public void OpenProject(string path) => _viewModel.OpenProject(path);

    /// <summary>Opens a legacy .dubset library passed on the command line or by the shell.</summary>
    public void OpenLibrary(string path) => _viewModel.OpenLibrary(path);

    private void OnLibrarySongDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list
            && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(list, source) is ListBoxItem)
        {
            _viewModel.LoadSelectedLibrarySong();
            e.Handled = true;
        }
    }

    private void OnLibrarySongKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            _viewModel.LoadSelectedLibrarySong();
            e.Handled = true;
        }
    }

    private void OnChooseStemsClick(object sender, RoutedEventArgs e) =>
        _viewModel.LoadStemDialogIntoFreeStrip();

    private void OnSidebarDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnSidebarDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.LoadStemsIntoFreeStrips(files);
        }

        e.Handled = true;
    }

    private void OnSplitDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnSplitDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.SplitSongs(files);
        }

        e.Handled = true;
    }

    private void OnGestureDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string gesture })
        {
            _viewModel.SetMasterGesture(gesture, true);
        }
    }

    private void OnGestureUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string gesture })
        {
            _viewModel.SetMasterGesture(gesture, false);
        }
    }

    private void OnGestureLostCapture(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string gesture })
        {
            _viewModel.SetMasterGesture(gesture, false);
        }
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (control)
        {
            switch (e.Key)
            {
                case Key.O:
                    _viewModel.OpenProjectDialog();
                    e.Handled = true;
                    break;
                case Key.S:
                    if (shift)
                    {
                        _viewModel.SaveProjectAs();
                    }
                    else
                    {
                        _viewModel.SaveProject();
                    }

                    e.Handled = true;
                    break;
                case Key.N:
                    _viewModel.NewProject();
                    e.Handled = true;
                    break;
                case Key.L:
                    _viewModel.ToggleLibrary();
                    e.Handled = true;
                    break;
                case Key.OemComma:
                    _viewModel.OpenAudioSettings();
                    e.Handled = true;
                    break;
            }

            return;
        }

        switch (e.Key)
        {
            case Key.F4:
                _viewModel.OpenAudioSettings();
                e.Handled = true;
                break;
            case Key.Space:
                _viewModel.TogglePlay();
                e.Handled = true;
                break;
            case Key.S:
                _viewModel.StopPlayback();
                e.Handled = true;
                break;
            case Key.R:
                _viewModel.ToggleRecord();
                e.Handled = true;
                break;
            case Key.Escape:
                _viewModel.Panic();
                e.Handled = true;
                break;
            case Key.Home:
                _viewModel.Rewind();
                e.Handled = true;
                break;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        if (!_viewModel.ConfirmClose())
        {
            e.Cancel = true;
            return;
        }

        _closing = true;
        _viewModel.Shutdown();
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        GC.SuppressFinalize(this);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
