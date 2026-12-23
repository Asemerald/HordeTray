using System.Windows;
using HordeTray.Settings;
using HordeTray.Ui;

namespace HordeTray;

public partial class App : Application
{
    private Mutex? _single;
    private TrayController? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool demo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
        int config = Array.FindIndex(e.Args, a => a.Equals("--config", StringComparison.OrdinalIgnoreCase));
        string path = config >= 0 && config + 1 < e.Args.Length ? e.Args[config + 1] : SettingsStore.DefaultPath;

        _single = new Mutex(initiallyOwned: true, demo ? @"Local\HordeTray.Demo" : @"Local\HordeTray", out bool first);
        if (!first)
        {
            Shutdown();
            return;
        }
        _tray = new TrayController(new SettingsStore(path), demo);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}
