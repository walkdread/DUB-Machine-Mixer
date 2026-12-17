using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DubStemMix.App;

/// <summary>
/// Starts the console explicitly so a broken settings file, audio device or XAML resource can never
/// close the app without a diagnostic. The log is the first thing to ask for in a bug report.
/// </summary>
public partial class App : Application
{
    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DubStemMix", "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log("AppDomain", args.ExceptionObject as Exception);

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();

            string? project = e.Args.FirstOrDefault(IsProjectFile);
            if (project is not null)
            {
                window.Dispatcher.BeginInvoke(
                    () => window.OpenProject(project),
                    DispatcherPriority.Background);
            }

            string? library = e.Args.FirstOrDefault(IsLibraryFile);
            if (library is not null)
            {
                window.Dispatcher.BeginInvoke(
                    () => window.OpenLibrary(library),
                    DispatcherPriority.Background);
            }
        }
        catch (Exception error)
        {
            Log("Startup", error);
            MessageBox.Show(
                $"DubStemMix could not start.\n\n{error.Message}\n\nLog: {LogPath}",
                "DubStemMix", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static bool IsProjectFile(string path) =>
        File.Exists(path) && string.Equals(Path.GetExtension(path), ".dubstem",
            StringComparison.OrdinalIgnoreCase);

    private static bool IsLibraryFile(string path) =>
        File.Exists(path) && string.Equals(Path.GetExtension(path), ".dubset",
            StringComparison.OrdinalIgnoreCase);

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("Dispatcher", e.Exception);
        MessageBox.Show(
            $"Something went wrong.\n\n{e.Exception.Message}\n\nLog: {LogPath}",
            "DubStemMix", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void Log(string source, Exception? error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}]\n{error}\n\n");
        }
        catch
        {
            // Diagnostics must never mask the original failure.
        }
    }
}
