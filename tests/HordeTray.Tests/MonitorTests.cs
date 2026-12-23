using HordeTray.Horde;
using HordeTray.Monitoring;
using HordeTray.Settings;

namespace HordeTray.Tests;

public sealed class MonitorTests : IDisposable
{
    private readonly StubHorde _server = new();
    private readonly List<HordeClient> _clients = [];

    public void Dispose()
    {
        _clients.ForEach(c => c.Dispose());
        _server.Dispose();
    }

    private JobMonitor Monitor(AppSettings settings)
    {
        HordeClient client = new(_server.Url, null);
        _clients.Add(client);
        return new JobMonitor(client, settings);
    }

    /// <summary>A one-step job. <paramref name="outcome"/> null means the step is still running.</summary>
    private static string Job(string id, string? outcome, int minute = 0, string name = "Cook", string stream = "main", bool finished = true, bool batches = true)
    {
        bool complete = outcome is not null && finished;
        string steps = outcome is null
            ? """{ "nodeIdx": 0, "name": "Build", "state": "Running" }"""
            : $$"""{ "nodeIdx": 0, "name": "Build", "state": "Completed", "outcome": "{{outcome}}" }""";
        string list = batches ? $$""", "batches": [{ "state": "{{(complete ? "Complete" : "Running")}}", "steps": [{{steps}}] }]""" : "";
        return $$"""
            { "id": "{{id}}", "name": "{{name}}", "streamId": "{{stream}}", "createTime": "2026-01-05T10:{{minute:00}}:00Z",
              "state": "{{(complete ? "Complete" : "Running")}}"{{list}} }
            """;
    }

    [Fact]
    public async Task Shows_active_jobs_first_then_the_newest()
    {
        _server.Jobs("main", 10, Job("new", "Success", 9), Job("old", "Success", 1), Job("run", null, 5));

        MonitorSnapshot snapshot = await Monitor(new() { Streams = ["main"] }).PollAsync(default);

        Assert.Equal(ConnectionState.Online, snapshot.Connection);
        Assert.Equal(["run", "new", "old"], snapshot.Jobs.Select(j => j.Id));
    }

    [Fact]
    public async Task Filters_look_further_back_and_still_respect_the_limit()
    {
        _server.Jobs("main", 10, Job("1", "Success", 1, "Tests"), Job("2", "Success", 2), Job("3", "Success", 3), Job("4", "Success", 4));

        MonitorSnapshot snapshot = await Monitor(new() { Streams = ["main"], Jobs = ["Cook"], MaxJobsPerStream = 2 }).PollAsync(default);

        Assert.Equal(["4", "3"], snapshot.Jobs.Select(j => j.Id));
    }

    [Fact]
    public async Task One_broken_stream_does_not_hide_the_others()
    {
        _server.Jobs("main", 10, Job("1", "Success"));

        MonitorSnapshot snapshot = await Monitor(new() { Streams = ["main", "typo"] }).PollAsync(default);

        Assert.Equal(ConnectionState.Online, snapshot.Connection);
        Assert.Single(snapshot.Jobs);
        Assert.Contains("typo", Assert.Single(snapshot.Problems));
    }

    [Fact]
    public async Task Keeps_the_last_jobs_and_slows_down_when_the_server_goes_away()
    {
        _server.Jobs("main", 10, Job("1", null));
        JobMonitor monitor = Monitor(new() { Streams = ["main"], ActivePollSeconds = 5, IdlePollSeconds = 30 });
        MonitorSnapshot online = await monitor.PollAsync(default);
        Assert.Equal(5, monitor.GetDelay(online).TotalSeconds);

        _server.Answers.Clear();
        MonitorSnapshot offline = await monitor.PollAsync(default);
        Assert.Equal(ConnectionState.Offline, offline.Connection);
        Assert.Single(offline.Jobs);
        Assert.Equal(online.UpdatedAt, offline.UpdatedAt);
        Assert.Equal(5, monitor.GetDelay(offline).TotalSeconds);

        for (int i = 0; i < 12; i++)
        {
            offline = await monitor.PollAsync(default);
        }
        Assert.Equal(120, monitor.GetDelay(offline).TotalSeconds);
    }

    [Fact]
    public async Task Idle_streams_are_polled_slowly()
    {
        _server.Jobs("main", 10, Job("1", "Success"));
        JobMonitor monitor = Monitor(new() { Streams = ["main"], IdlePollSeconds = 30 });

        Assert.Equal(30, monitor.GetDelay(await monitor.PollAsync(default)).TotalSeconds);
    }

    [Fact]
    public async Task Follows_a_running_job_after_it_left_the_list()
    {
        JobMonitor monitor = Monitor(new() { Streams = ["main"], MaxJobsPerStream = 1 });
        _server.Jobs("main", 1, Job("long", null, 1));
        await monitor.PollAsync(default);

        _server.Jobs("main", 1, Job("quick", "Success", 2));
        _server.Answers["/api/v1/jobs/long"] = (200, Job("long", null, 1));

        Assert.Equal("long", Assert.Single((await monitor.PollAsync(default)).Jobs).Id);
    }

    [Fact]
    public async Task Drops_a_running_job_that_was_deleted()
    {
        JobMonitor monitor = Monitor(new() { Streams = ["main"] });
        _server.Jobs("main", 10, Job("gone", null));
        await monitor.PollAsync(default);
        _server.Jobs("main", 10);

        MonitorSnapshot snapshot = await monitor.PollAsync(default);

        Assert.Equal(ConnectionState.Online, snapshot.Connection);
        Assert.Empty(snapshot.Jobs);
    }

    [Fact]
    public async Task Fetches_steps_once_when_the_list_has_none()
    {
        _server.Jobs("main", 10, Job("1", "Failure", batches: false));
        _server.Answers["/api/v1/jobs/1"] = (200, Job("1", "Failure"));
        JobMonitor monitor = Monitor(new() { Streams = ["main"] });

        await monitor.PollAsync(default);
        MonitorSnapshot snapshot = await monitor.PollAsync(default);

        Assert.Equal(JobStatus.Failure, Assert.Single(snapshot.Jobs).Status);
        Assert.Single(_server.Requests, r => r.Path == "/api/v1/jobs/1");
    }

    [Fact]
    public async Task Refresh_wakes_the_loop()
    {
        _server.Jobs("main", 10);
        JobMonitor monitor = Monitor(new() { Streams = ["main"], IdlePollSeconds = 3600 });
        using SemaphoreSlim polled = new(0);
        monitor.Updated += _ => polled.Release();
        using CancellationTokenSource stop = new();
        Task loop = monitor.RunAsync(stop.Token);

        Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(10)));
        monitor.RequestRefresh();
        monitor.RequestRefresh();
        Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(10)));

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
    }

    private async Task<string[]> NotificationsAsync(AppSettings settings, params string[][] polls)
    {
        JobMonitor monitor = Monitor(settings);
        JobNotifier notifier = new(settings);
        List<string> titles = [];
        foreach (string[] jobs in polls)
        {
            _server.Jobs("main", settings.MaxJobsPerStream, jobs);
            titles.AddRange(notifier.Observe(await monitor.PollAsync(default)).Select(n => n.Title));
        }
        return [.. titles];
    }

    private static readonly AppSettings s_main = new() { Streams = ["main"] };

    [Fact]
    public async Task Existing_results_are_not_announced_at_startup() =>
        Assert.Empty(await NotificationsAsync(s_main, [Job("1", "Success"), Job("2", "Failure")], [Job("1", "Success"), Job("2", "Failure")]));

    [Fact]
    public async Task Announces_a_job_that_finishes_only_once() =>
        Assert.Equal(["Cook succeeded"], await NotificationsAsync(s_main, [Job("1", null)], [Job("1", "Success")], [Job("1", "Success")]));

    [Fact]
    public async Task Announces_a_failure_once_even_before_the_job_ends() =>
        Assert.Equal(["Cook failed"], await NotificationsAsync(s_main,
            [Job("1", null)], [Job("1", "Failure", finished: false)], [Job("1", "Failure")]));

    [Fact]
    public async Task Announces_a_job_that_started_and_finished_between_two_polls() =>
        Assert.Equal(["Cook finished with warnings"], await NotificationsAsync(s_main,
            [Job("1", "Success", 1)], [Job("2", "Warnings", 2), Job("1", "Success", 1)]));

    [Fact]
    public async Task Old_job_coming_back_into_the_list_is_not_news() =>
        Assert.Empty(await NotificationsAsync(s_main, [Job("2", "Success", 2)], [Job("1", "Failure", 1)]));

    [Fact]
    public async Task Respects_the_notification_setting() =>
        Assert.Empty(await NotificationsAsync(s_main with { NotifyOn = ["failure"] }, [Job("1", null)], [Job("1", "Success")]));
}
