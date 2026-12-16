using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DubStemMix.App.ViewModels;

namespace DubStemMix.App.Views;

/// <summary>Screen chrome of one console strip; all state lives in <see cref="StripViewModel"/>.</summary>
public partial class StripView : UserControl
{
    public StripView()
    {
        InitializeComponent();
    }

    private StripViewModel? ViewModel => DataContext as StripViewModel;

    private static PadButtonViewModel? PadOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as PadButtonViewModel;

    private void OnStripMouseDown(object sender, MouseButtonEventArgs e) =>
        ViewModel?.SelectCommand.Execute(null);

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
        {
            return;
        }

        ViewModel?.RenameStemCommand.Execute(null);
        e.Handled = true;
    }

    private void OnKnobCommitted(object sender, EventArgs e)
    {
        if (sender is FrameworkElement { DataContext: KnobViewModel knob })
        {
            knob.Release();
        }
    }

    private void OnPadDown(object sender, MouseButtonEventArgs e) => PadOf(sender)?.Press();

    private void OnPadUp(object sender, MouseButtonEventArgs e)
    {
        PadButtonViewModel? pad = PadOf(sender);
        if (pad is { Kind: PadKind.Momentary })
        {
            pad.Release();
        }
    }

    private void OnPadLostCapture(object sender, MouseEventArgs e)
    {
        PadButtonViewModel? pad = PadOf(sender);
        if (pad is { Kind: PadKind.Momentary, IsActive: true })
        {
            pad.Release();
        }
    }

    private bool CanAccept(DragEventArgs e) =>
        ViewModel is { CanEditStem: true } && e.Data.GetDataPresent(DataFormats.FileDrop);

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (CanAccept(e))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanAccept(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) =>
        DropOverlay.Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!CanAccept(e) || ViewModel is not { } strip)
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            strip.DropFiles(files);
        }

        e.Handled = true;
    }
}
