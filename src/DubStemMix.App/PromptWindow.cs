using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DubStemMix.App;

/// <summary>A tiny themed text prompt: the app only needs names, not a full dialog framework.</summary>
public static class PromptWindow
{
    public static string? Show(string title, string prompt, string initial)
    {
        var window = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Theme.Background,
            Foreground = Theme.Text,
            ShowInTaskbar = false,
        };
        if (Application.Current?.MainWindow is { } owner && owner != window)
        {
            window.Owner = owner;
        }

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = prompt.ToUpperInvariant(),
            Foreground = Theme.Muted,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 7),
        });
        var box = new TextBox
        {
            Text = initial,
            FontSize = 15,
            Padding = new Thickness(8, 6, 8, 6),
            Background = Theme.Panel,
            Foreground = Theme.Text,
            BorderBrush = Theme.BorderBright,
            CaretBrush = Theme.Gold,
        };
        root.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var cancel = new Button
        {
            Content = "CANCEL",
            Width = 86,
            Height = 28,
            Margin = new Thickness(0, 0, 8, 0),
            Background = Theme.Panel,
            Foreground = Theme.Muted,
            BorderBrush = Theme.BorderBright,
        };
        var accept = new Button
        {
            Content = "OK",
            Width = 86,
            Height = 28,
            Background = Theme.Gold,
            Foreground = Theme.Background,
            BorderBrush = Theme.Gold,
            FontWeight = FontWeights.SemiBold,
        };
        cancel.Click += (_, _) =>
        {
            window.DialogResult = false;
            window.Close();
        };
        accept.Click += (_, _) =>
        {
            window.DialogResult = true;
            window.Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        root.Children.Add(buttons);
        window.Content = root;
        window.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                window.DialogResult = false;
                window.Close();
            }
            else if (args.Key == Key.Enter && ReferenceEquals(Keyboard.FocusedElement, box))
            {
                window.DialogResult = true;
                window.Close();
            }
        };
        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        return window.ShowDialog() == true && !string.IsNullOrWhiteSpace(box.Text) ? box.Text : null;
    }
}
