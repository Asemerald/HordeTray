using System.Drawing;
using HordeTray.Demo;
using HordeTray.Horde;
using HordeTray.Monitoring;
using HordeTray.Settings;
using HordeTray.Ui;

namespace HordeTray.Tests;

public sealed class UiTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 5, 14, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Demo_plays_a_full_story_without_any_network()
    {
        ManualTime time = new();
        AppSettings settings = new() { Streams = DemoHordeHandler.Streams };
        using HordeClient client = new(DemoHordeHandler.Server, null, new DemoHordeHandler(time));
        JobMonitor monitor = new(client, settings, time);
        JobNotifier notifier = new(settings);
        PanelViewModel panel = new();
        List<string> titles = [];
        List<string> headlines = [];

        for (int second = 0; second <= 50; second++)
        {
            MonitorSnapshot snapshot = await monitor.PollAsync(default);
            Assert.Empty(snapshot.Problems);
            titles.AddRange(notifier.Observe(snapshot).Select(n => n.Title));
            panel.Update(snapshot, "Demo", null, time.Now);
            headlines.Add(panel.Headline);
            Assert.Equal(snapshot.Jobs.Select(j => j.Id), panel.Rows.Select(r => r.Id));
            time.Now += TimeSpan.FromSeconds(1);
        }

        Assert.Equal(["Gauntlet Tests failed", "Hotfix Build succeeded", "Nightly Cook succeeded"], titles);
        Assert.Equal("2 running", headlines[0]);
        Assert.Equal("Something is broken", headlines[^1]);
    }

    [Fact]
    public void Panel_explains_every_connection_state()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch.AddHours(1);
        PanelViewModel panel = new();

        panel.Update(MonitorSnapshot.Empty(ConnectionState.NotConfigured), null, null, now);
        Assert.Equal("Setup needed", panel.Headline);
        Assert.True(panel.IsEmpty);

        panel.Update(new(ConnectionState.Offline, [], ["The server cannot be reached."], now.AddMinutes(-5)), "horde", "Bad settings", now);
        Assert.Equal("horde · last seen 5 min ago", panel.Connection);
        Assert.Equal("Bad settings\nThe server cannot be reached.", panel.Problem);

        panel.Update(new(ConnectionState.Online, [], [], now), "horde", null, now);
        Assert.Equal("Nothing to report", panel.Headline);
        Assert.Equal("", panel.Problem);
    }

    [Theory]
    [InlineData(-5, "0s")]
    [InlineData(59, "59s")]
    [InlineData(65, "1m 05s")]
    [InlineData(3_725, "1h 02m")]
    [InlineData(100_000, "27h 46m")]
    public void Formats_durations(int seconds, string expected) =>
        Assert.Equal(expected, JobRow.FormatDuration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Step_bar_keeps_failures_visible_when_steps_are_merged()
    {
        StepStatus[] steps = [.. Enumerable.Repeat(StepStatus.Success, 500)];
        steps[251] = StepStatus.Failure;

        IReadOnlyList<StepStatus> fitted = StepBar.Fit(steps, 70);

        Assert.Equal(70, fitted.Count);
        Assert.Single(fitted, StepStatus.Failure);
        Assert.Same(steps, StepBar.Fit(steps, 500));
    }

    [Fact]
    public void Every_icon_look_is_distinct_and_creates_a_valid_icon()
    {
        List<TrayLook> looks = [new(false, Health.Unknown, null)];
        foreach (Health health in Enum.GetValues<Health>())
        {
            looks.Add(new(true, health, null));
            looks.Add(new(true, health, 12));
        }

        HashSet<string> images = [];
        foreach (TrayLook look in looks)
        {
            using Icon icon = TrayIconRenderer.CreateIcon(look, 16);
            Assert.Equal(16, icon.Width);
            using Bitmap bitmap = TrayIconRenderer.Draw(look, 16);
            string pixels = string.Concat(Enumerable.Range(0, 256).Select(i => bitmap.GetPixel(i % 16, i / 16).ToArgb().ToString("X8")));
            Assert.True(images.Add(pixels), $"{look} looks like another state");
        }
    }

    [Theory]
    [InlineData("http://horde:5000", true)]
    [InlineData("https://horde", false)]
    [InlineData("http://localhost:5000", false)]
    public void Warns_when_a_token_would_travel_in_clear(string server, bool exposed) =>
        Assert.Equal(exposed, TokenWindow.IsExposed(new Uri(server)));

    private static System.Windows.Visibility Warning(TokenWindow window) =>
        ((System.Windows.UIElement)window.FindName("HttpWarning")).Visibility;

    [Fact]
    public void Token_window_opens_and_warns_only_on_plain_http()
    {
        Exception? failure = null;
        Thread ui = new(() =>
        {
            try
            {
                TokenStore store = new(Path.Combine(Path.GetTempPath(), "hordetray-unused.dat"));
                Assert.Equal(System.Windows.Visibility.Visible, Warning(new TokenWindow(store, new Uri("http://horde:5000/"))));
                Assert.Equal(System.Windows.Visibility.Collapsed, Warning(new TokenWindow(store, new Uri("https://horde/"))));
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        Assert.Null(failure);
    }
}
