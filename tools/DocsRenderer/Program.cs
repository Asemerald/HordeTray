// Regenerates the README images and the app icon from the real UI code, fed by the demo data.
// Usage: dotnet run --project tools/DocsRenderer
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocsRenderer;
using HordeTray.Demo;
using HordeTray.Horde;
using HordeTray.Monitoring;
using HordeTray.Settings;
using HordeTray.Ui;

string root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "HordeTray.slnx")))
{
    root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("Run this from the repository.");
}
string images = Path.Combine(root, "docs", "images");

Exception? failure = null;
Thread ui = new(() =>
{
    try
    {
        _ = new Application();
        Render();
    }
    catch (Exception ex)
    {
        failure = ex;
    }
});
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
if (failure is not null)
{
    Console.Error.WriteLine(failure);
    return 1;
}
Console.WriteLine($"Images written to {images}");
return 0;

void Render()
{
    const int Seconds = 46;
    DemoTime time = new();
    AppSettings settings = new() { Streams = DemoHordeHandler.Streams, MaxJobsPerStream = 3 };
    using HordeClient client = new(DemoHordeHandler.Server, null, new DemoHordeHandler(time));
    JobMonitor monitor = new(client, settings, time);
    PanelViewModel viewModel = new();
    Scene animated = new(viewModel, dark: true, height: 676);
    Scene dark = new(viewModel, dark: true, height: 584);
    Scene light = new(viewModel, dark: false, height: 584);

    List<(BitmapSource, int)> frames = [];
    for (int second = 0; second <= Seconds; second++)
    {
        MonitorSnapshot snapshot = monitor.PollAsync(default).GetAwaiter().GetResult();
        viewModel.Update(snapshot, "horde.example.com", null, time.Now);
        TrayLook look = TrayLook.From(snapshot);
        frames.Add((animated.Capture(look, time.Now, 1.5), second == Seconds ? 2500 : 200));
        if (second == 5)
        {
            SavePng(dark.Capture(look, time.Now, 2), Path.Combine(images, "panel-dark.png"));
            SavePng(light.Capture(look, time.Now, 2), Path.Combine(images, "panel-light.png"));
        }
        time.Now += TimeSpan.FromSeconds(1);
    }
    GifWriter.Write(Path.Combine(images, "demo.gif"), frames);

    (string, TrayLook)[] states =
    [
        ("running", new(true, Health.Good, 14)), ("running-broken", new(true, Health.Bad, 14)), ("good", new(true, Health.Good, null)),
        ("warnings", new(true, Health.Warnings, null)), ("broken", new(true, Health.Bad, null)), ("offline", new(false, Health.Unknown, null)),
    ];
    foreach ((string name, TrayLook look) in states)
    {
        SavePng(ToImage(look, 64), Path.Combine(images, $"icon-{name}.png"));
    }
    IconWriter.Write(Path.Combine(root, "src", "HordeTray", "app.ico"), new(true, Health.Good, 17), [16, 20, 24, 32, 48, 64, 256]);
}

static void SavePng(BitmapSource image, string path)
{
    PngBitmapEncoder encoder = new();
    encoder.Frames.Add(BitmapFrame.Create(image));
    using FileStream file = File.Create(path);
    encoder.Save(file);
}

static BitmapSource ToImage(TrayLook look, int size)
{
    using System.Drawing.Bitmap bitmap = TrayIconRenderer.Draw(look, size);
    using MemoryStream stream = new();
    bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
    stream.Position = 0;
    return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
}

/// <summary>Time that only moves when the renderer says so, so every run gives the same images.</summary>
internal sealed class DemoTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 1, 5, 14, 7, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>The real panel above a strip of taskbar.</summary>
internal sealed class Scene
{
    private const double Width = 440, BarHeight = 48;

    private readonly Grid _root;
    private readonly Image _icon = new() { Width = 20, Height = 20, Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock _clock = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };

    public Scene(PanelViewModel viewModel, bool dark, double height)
    {
        _root = new Grid { Width = Width, Height = height };
        static SolidColorBrush Solid(string color) => new((Color)ColorConverter.ConvertFromString(color));

        PanelView view = new() { DataContext = viewModel, Margin = new Thickness(0, 0, 12, BarHeight + 12) };
        view.HorizontalAlignment = HorizontalAlignment.Right;
        view.VerticalAlignment = VerticalAlignment.Bottom;
        Theme.Apply(view, dark);

        _clock.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _clock.Foreground = Solid(dark ? "#EEF0F3" : "#1A1D21");
        StackPanel tray = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        tray.Children.Add(_icon);
        tray.Children.Add(_clock);

        _root.Background = Solid(dark ? "#3A4658" : "#B9C6D6");
        _root.Children.Add(new Border
        {
            Height = BarHeight,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = Solid(dark ? "#17191D" : "#EDF0F4"),
            Child = tray,
        });
        _root.Children.Add(view);
    }

    public BitmapSource Capture(TrayLook look, DateTimeOffset now, double scale)
    {
        using (System.Drawing.Bitmap bitmap = TrayIconRenderer.Draw(look, 40))
        using (MemoryStream stream = new())
        {
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;
            _icon.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        _clock.Text = now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        // Let bindings and item templates settle before drawing.
        _root.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _root.Measure(new Size(Width, _root.Height));
        _root.Arrange(new Rect(0, 0, Width, _root.Height));
        _root.UpdateLayout();
        _root.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        RenderTargetBitmap target = new((int)(Width * scale), (int)(_root.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(_root);
        target.Freeze();
        return target;
    }
}
