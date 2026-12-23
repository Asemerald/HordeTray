using System.Net;
using System.Net.Http.Json;

namespace HordeTray.Demo;

/// <summary>
/// Stands in for the network in demo mode: answers like a Horde server with invented jobs that progress over time.
/// Nothing leaves the computer.
/// </summary>
public sealed class DemoHordeHandler(TimeProvider? time = null) : HttpMessageHandler
{
    public static readonly Uri Server = new("https://horde.example.com/");
    public static readonly IReadOnlyList<string> Streams = ["skyfall-main", "skyfall-release"];

    private sealed record DemoJob(
        string Id, string Name, string Stream, int Change, string User, int StartsAt, (string Name, int Seconds)[] Steps,
        int FailsAt = -1, int WarnsAt = -1);

    private static readonly DemoJob[] s_jobs =
    [
        new("a1", "Nightly Cook", "skyfall-main", 48213, "Ada Lovelace", -34,
        [
            ("Sync Workspace", 6), ("Compile Editor", 14), ("Compile Game Win64", 12), ("Compile Server Linux", 10),
            ("Cook Win64 Client", 14), ("Cook Linux Server", 8), ("Stage", 4), ("Package Win64", 6), ("Upload Build", 4),
        ]),
        new("a2", "Gauntlet Tests", "skyfall-main", 48219, "Grace Hopper", -9,
            [("Compile Test Client", 8), ("Boot Test", 6), ("Networking", 7), ("Save Games", 6), ("Performance", 8)], FailsAt: 2),
        new("a3", "Hotfix Build", "skyfall-release", 48220, "Alan Turing", 13,
            [("Compile Game Win64", 6), ("Cook Win64 Client", 6), ("Package Win64", 4)]),
        new("b1", "Incremental Editor", "skyfall-main", 48207, "Katherine Johnson", -1500,
            [("Compile Editor", 190), ("Submit Binaries", 22)]),
        new("b2", "Shader Validation", "skyfall-release", 48198, "Ada Lovelace", -4100,
            [("Compile Shaders", 260), ("Validate PSOs", 85), ("Report", 9)], WarnsAt: 1),
        new("b3", "Release Candidate", "skyfall-release", 48190, "Alan Turing", -9800,
            [("Compile", 640), ("Cook", 1310), ("Package", 240), ("Smoke Test", 130)]),
    ];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly DateTimeOffset _origin = (time ?? TimeProvider.System).GetUtcNow();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        double now = (_time.GetUtcNow() - _origin).TotalSeconds;
        string query = Uri.UnescapeDataString(request.RequestUri!.Query);
        object[] jobs = [.. s_jobs
            .Where(j => j.StartsAt <= now && query.Contains($"streamId={j.Stream}&", StringComparison.Ordinal))
            .Select(j => Describe(j, now))];
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(jobs) });
    }

    private object Describe(DemoJob job, double now)
    {
        List<object> steps = [];
        double start = job.StartsAt;
        bool broken = false;
        for (int i = 0; i < job.Steps.Length; i++)
        {
            (string name, int seconds) = job.Steps[i];
            double end = start + seconds;
            string state = broken ? "Skipped" : now >= end ? "Completed" : now >= start ? "Running" : "Waiting";
            string outcome = state != "Completed" ? "Unspecified" : i == job.FailsAt ? "Failure" : i == job.WarnsAt ? "Warnings" : "Success";
            steps.Add(new { nodeIdx = i, name, state, outcome });
            broken |= outcome == "Failure";
            start = broken && state == "Skipped" ? start : end;
        }

        bool complete = now >= start;
        return new
        {
            id = job.Id,
            name = job.Name,
            streamId = job.Stream,
            templateId = job.Name.ToLowerInvariant().Replace(' ', '-'),
            change = job.Change,
            startedByUserInfo = new { id = job.User, name = job.User },
            createTime = _origin.AddSeconds(job.StartsAt),
            state = complete ? "Complete" : "Running",
            batches = new[]
            {
                new
                {
                    groupIdx = 0,
                    state = complete ? "Complete" : "Running",
                    startTime = _origin.AddSeconds(job.StartsAt),
                    finishTime = complete ? _origin.AddSeconds(start) : (DateTimeOffset?)null,
                    steps,
                },
            },
        };
    }
}
