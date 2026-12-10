using System.IO;
using System.Windows;
using System.Windows.Threading;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper;

public partial class App : Application
{
    Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\StageTourDrumMapper.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Stage Tour Drum Mapper is already running.", "Stage Tour Drum Mapper", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
        try
        {
            new MainWindow().Show();
        }
        catch (Exception ex)
        {
            // Without a window the app would linger invisibly and block relaunching, so report and quit.
            Log(ex);
            MessageBox.Show("Stage Tour Drum Mapper couldn't start: " + ex.Message, "Stage Tour Drum Mapper", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ProfileStore.DefaultRoot);
            File.AppendAllText(Path.Combine(ProfileStore.DefaultRoot, "error.log"), $"{DateTime.Now:u} {ex}\n\n");
        }
        catch (Exception) { }
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        MessageBox.Show("Something went wrong: " + e.Exception.Message, "Stage Tour Drum Mapper", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
