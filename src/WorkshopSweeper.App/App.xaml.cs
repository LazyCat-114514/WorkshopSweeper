using System.Windows;
using System.Windows.Threading;
using WorkshopSweeper.App.Services;

namespace WorkshopSweeper.App;

public partial class App : Application
{
    public AppOptions Options { get; private set; } = new();
    public SettingsStore Settings { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Options = AppOptions.Parse(e.Args);
        Settings = new SettingsStore(Options.DataDirectory);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var window = new MainWindow(Options, Settings);
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Settings.Log("Unhandled UI exception: " + e.Exception);
        }
        catch
        {
            // Never let logging mask the original failure.
        }

        MessageBox.Show(
            "工坊清道夫遇到一个未预期的问题，已记录到日志。\n\n" + e.Exception.Message,
            "工坊清道夫",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
