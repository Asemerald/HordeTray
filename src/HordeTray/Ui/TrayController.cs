using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using HordeTray.Demo;
using HordeTray.Horde;
using HordeTray.Monitoring;
using HordeTray.Settings;
using WinForms = System.Windows.Forms;

namespace HordeTray.Ui;

/// <summary>Owns the tray icon and connects settings, monitoring and UI. Everything here runs on the UI thread.</summary>
public sealed class TrayController : IDisposable
{
    private readonly SettingsStore _store;
    private readonly TokenStore _tokens;
    private readonly StartupRegistration _startup;
    private readonly bool _demo;
    private readonly PanelViewModel _viewModel = new();
    private readonly PanelWindow _panel;
    private readonly WinForms.NotifyIcon _icon;
    private readonly DispatcherTimer _timer;

    private AppSettings _settings = new();
    private string? _settingsProblem;
    private MonitorSnapshot _snapshot = MonitorSnapshot.Empty(ConnectionState.NotConfigured);
    private TrayLook? _look;
    private JobMonitor? _monitor;
    private JobNotifier? _notifier;
    private CancellationTokenSource? _running;
    private string? _notifiedJob;

    public TrayController(SettingsStore store, bool demo)
    {
        (_store, _demo) = (store, demo);
        _tokens = new TokenStore(Path.Combine(store.Folder, "token.dat"));
        string command = $"\"{Environment.ProcessPath}\"";
        if (store.FilePath != Path.GetFullPath(SettingsStore.DefaultPath))
        {
            command += $" --config \"{store.FilePath}\"";
        }
        _startup = new StartupRegistration(command);

        _panel = new PanelWindow(_viewModel);
        _panel.View.RefreshRequested += () => _monitor?.RequestRefresh();
        _panel.View.SettingsRequested += OpenSettings;
        _panel.View.JobRequested += OpenJob;

        _icon = new WinForms.NotifyIcon { ContextMenuStrip = CreateMenu() };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                _panel.Toggle();
            }
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_notifiedJob is string id)
            {
                OpenJob(id);
            }
        };

        bool firstLaunch = !demo && store.EnsureExists();
        LoadSettings();
        _icon.Visible = true;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        if (firstLaunch || demo)
        {
            _panel.ShowPanel();
        }
    }

    private WinForms.ContextMenuStrip CreateMenu()
    {
        WinForms.ContextMenuStrip menu = new();
        WinForms.ToolStripMenuItem startup = new("Start with Windows", null, (_, _) => _startup.IsEnabled = !_startup.IsEnabled);
        WinForms.ToolStripItem token = menu.Items.Add("Set access token…", null, (_, _) => EditToken());
        menu.Items.Insert(0, new WinForms.ToolStripMenuItem("Show jobs", null, (_, _) => _panel.ShowPanel()));
        menu.Items.Insert(1, new WinForms.ToolStripMenuItem("Refresh now", null, (_, _) => _monitor?.RequestRefresh()));
        menu.Items.Insert(2, new WinForms.ToolStripSeparator());
        menu.Items.Insert(3, new WinForms.ToolStripMenuItem("Open settings file", null, (_, _) => OpenSettings()));
        menu.Items.Add(startup);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Application.Current.Shutdown());
        menu.Opening += (_, _) =>
        {
            startup.Checked = _startup.IsEnabled;
            startup.Enabled = !_demo;
            token.Enabled = !_demo && _settings.Server is not null;
        };
        return menu;
    }

    private void OnTick()
    {
        if (!_demo && _store.HasChanged())
        {
            LoadSettings();
        }
        else if (_panel.IsVisible)
        {
            _viewModel.Tick(DateTimeOffset.UtcNow);
        }
    }

    private void LoadSettings()
    {
        if (_demo)
        {
            _settings = new AppSettings { Streams = DemoHordeHandler.Streams, ActivePollSeconds = 2, IdlePollSeconds = 5 };
            Start(DemoHordeHandler.Server, new HordeClient(DemoHordeHandler.Server, null, new DemoHordeHandler()));
            return;
        }
        try
        {
            _settings = _store.Load();
            _settingsProblem = null;
        }
        catch (SettingsException ex)
        {
            // Keep working with the last valid settings.
            _settingsProblem = ex.Message;
            Render();
            return;
        }
        Restart();
    }

    private void Restart()
    {
        if (_settings is { IsConfigured: true, Server: Uri server })
        {
            string? token = _tokens.Load(server);
            Start(server, new HordeClient(server, token));
        }
        else
        {
            Stop();
            _snapshot = MonitorSnapshot.Empty(ConnectionState.NotConfigured);
            Render();
        }
    }

    private void Start(Uri server, HordeClient client)
    {
        Stop();
        CancellationTokenSource running = new();
        JobMonitor monitor = new(client, _settings);
        (_running, _monitor, _notifier) = (running, monitor, new JobNotifier(_settings));
        _snapshot = MonitorSnapshot.Empty(ConnectionState.Connecting);
        Render();

        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        monitor.Updated += snapshot => dispatcher.BeginInvoke(() =>
        {
            // Ignore a late answer from a monitor that was replaced.
            if (_monitor == monitor)
            {
                OnUpdated(snapshot);
            }
        });
        _ = Task.Run(async () =>
        {
            using (client)
            {
                try
                {
                    await monitor.RunAsync(running.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Settings changed or the app is closing.
                }
                catch (Exception ex)
                {
                    // A bug must be visible: crash instead of showing stale jobs forever.
                    _ = dispatcher.BeginInvoke(() => ExceptionDispatchInfo.Throw(ex));
                }
            }
        });
    }

    private void Stop()
    {
        _running?.Cancel();
        _running?.Dispose();
        (_running, _monitor, _notifier) = (null, null, null);
    }

    private void OnUpdated(MonitorSnapshot snapshot)
    {
        _snapshot = snapshot;
        Render();

        IReadOnlyList<JobNotification> notifications = _notifier!.Observe(snapshot);
        if (notifications.Count == 0)
        {
            return;
        }
        // Windows shows one balloon at a time: lead with the worst news and count the rest.
        JobNotification main = notifications.MinBy(n => n.Result switch { "failure" => 0, "warnings" => 1, _ => 2 })!;
        string more = notifications.Count > 1 ? $"\nand {notifications.Count - 1} more" : "";
        _notifiedJob = main.Job.Id;
        _icon.ShowBalloonTip(5000, main.Title, main.Text + more, main.Result switch
        {
            "failure" => WinForms.ToolTipIcon.Error,
            "warnings" => WinForms.ToolTipIcon.Warning,
            _ => WinForms.ToolTipIcon.Info,
        });
    }

    private void Render()
    {
        string? server = _demo ? "Demo" : _settings.Server?.Authority;
        _viewModel.Update(_snapshot, server, _settingsProblem, DateTimeOffset.UtcNow);

        string text = $"HordeTray: {PanelViewModel.Summarize(_snapshot)}";
        _icon.Text = text.Length > 127 ? text[..127] : text;

        TrayLook look = TrayLook.From(_snapshot);
        if (look != _look)
        {
            _look = look;
            System.Drawing.Icon? old = _icon.Icon;
            _icon.Icon = TrayIconRenderer.CreateIcon(look, WinForms.SystemInformation.SmallIconSize.Width);
            old?.Dispose();
        }
    }

    private void EditToken()
    {
        if (_settings.Server is Uri server && new TokenWindow(_tokens, server).ShowDialog() == true)
        {
            Restart();
        }
    }

    private void OpenSettings()
    {
        if (!_demo)
        {
            // Notepad on purpose: .json has no default program on many computers.
            _store.EnsureExists();
            Launch(Path.Combine(Environment.SystemDirectory, "notepad.exe"), _store.FilePath);
        }
    }

    private void OpenJob(string id)
    {
        // The address always starts with the configured http(s) server; only the escaped ID comes from Horde.
        if (!_demo && _settings.Server is Uri server)
        {
            Launch(HordeClient.GetJobPage(server, id).AbsoluteUri);
        }
    }

    private static void Launch(string target, params string[] arguments)
    {
        try
        {
            ProcessStartInfo start = new(target) { UseShellExecute = true };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            Process.Start(start)?.Dispose();
        }
        catch (Win32Exception)
        {
            MessageBox.Show($"Windows could not open {target}.", "HordeTray", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        Stop();
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
