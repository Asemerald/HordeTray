using System.Net;
using HordeTray.Horde;
using HordeTray.Settings;

namespace HordeTray.Monitoring;

/// <summary>Polls Horde for the configured streams and publishes snapshots.</summary>
public sealed class JobMonitor(HordeClient client, AppSettings settings, TimeProvider? time = null)
{
    private static readonly TimeSpan s_maxBackoff = TimeSpan.FromMinutes(2);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly Dictionary<string, IReadOnlyList<HordeJob>> _lastJobs = [];
    private DateTimeOffset? _updatedAt;
    private int _failures;

    /// <summary>Raised after every poll, on a background thread.</summary>
    public event Action<MonitorSnapshot>? Updated;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            MonitorSnapshot snapshot = await PollAsync(cancellationToken).ConfigureAwait(false);
            Updated?.Invoke(snapshot);
            await _wake.WaitAsync(GetDelay(snapshot), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Polls now instead of waiting for the next turn.</summary>
    public void RequestRefresh()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A refresh is already pending.
        }
    }

    public async Task<MonitorSnapshot> PollAsync(CancellationToken cancellationToken)
    {
        (string Stream, IReadOnlyList<HordeJob>? Jobs, string? Problem)[] results =
            await Task.WhenAll(settings.Streams.Select(s => PollStreamAsync(s, cancellationToken))).ConfigureAwait(false);

        foreach (var (stream, jobs, _) in results)
        {
            if (jobs is not null)
            {
                _lastJobs[stream] = jobs;
            }
        }

        bool online = results.Any(r => r.Jobs is not null);
        _failures = online ? 0 : _failures + 1;
        if (online)
        {
            _updatedAt = _time.GetUtcNow();
        }

        // A stream that fails keeps showing its last known jobs, next to the problem.
        JobSummary[] summaries = [.. _lastJobs.Values
            .SelectMany(jobs => jobs
                .Where(IsFollowed)
                .Select(JobSummary.From)
                .OrderByDescending(j => j.IsActive)
                .ThenByDescending(j => j.CreateTime)
                .Take(settings.MaxJobsPerStream))
            .OrderByDescending(j => j.IsActive)
            .ThenByDescending(j => j.CreateTime)];

        return new MonitorSnapshot(
            online ? ConnectionState.Online : ConnectionState.Offline,
            summaries,
            [.. results.Select(r => r.Problem).OfType<string>().Distinct()],
            _updatedAt);
    }

    public TimeSpan GetDelay(MonitorSnapshot snapshot)
    {
        if (snapshot.Connection == ConnectionState.Offline)
        {
            double seconds = settings.ActivePollSeconds * Math.Pow(2, Math.Min(_failures - 1, 10));
            return TimeSpan.FromSeconds(Math.Min(seconds, s_maxBackoff.TotalSeconds));
        }
        return TimeSpan.FromSeconds(snapshot.ActiveJobs.Any() ? settings.ActivePollSeconds : settings.IdlePollSeconds);
    }

    private async Task<(string, IReadOnlyList<HordeJob>?, string?)> PollStreamAsync(string stream, CancellationToken cancellationToken)
    {
        try
        {
            // With filters, look further back so that enough matching jobs remain.
            bool filtered = settings.Jobs.Count + settings.ExcludeJobs.Count + settings.StartedBy.Count > 0;
            int count = filtered ? Math.Min(settings.MaxJobsPerStream * 5, 100) : settings.MaxJobsPerStream;
            List<HordeJob> jobs = [.. await client.GetJobsAsync(stream, count, cancellationToken).ConfigureAwait(false)];

            IReadOnlyList<HordeJob> previous = _lastJobs.GetValueOrDefault(stream, []);
            await AddLongRunningJobsAsync(jobs, previous, cancellationToken).ConfigureAwait(false);
            await AddMissingDetailsAsync(jobs, previous, cancellationToken).ConfigureAwait(false);
            return (stream, jobs, null);
        }
        catch (HordeException ex)
        {
            return (stream, null, ex.Message);
        }
    }

    /// <summary>Newer jobs can push a job out of the list while it is still running: keep following it by ID.</summary>
    private async Task AddLongRunningJobsAsync(List<HordeJob> jobs, IReadOnlyList<HordeJob> previous, CancellationToken cancellationToken)
    {
        HashSet<string> listed = [.. jobs.Select(j => j.Id)];
        foreach (HordeJob job in previous.Where(j => j.State != HordeJobState.Complete && !listed.Contains(j.Id) && IsFollowed(j)))
        {
            try
            {
                jobs.Add(await client.GetJobAsync(job.Id, cancellationToken).ConfigureAwait(false));
            }
            catch (HordeException ex) when (ex.Status == HttpStatusCode.NotFound)
            {
                // The job was deleted.
            }
        }
    }

    /// <summary>Fetches the steps of a job when the list does not include them.</summary>
    private async Task AddMissingDetailsAsync(List<HordeJob> jobs, IReadOnlyList<HordeJob> previous, CancellationToken cancellationToken)
    {
        for (int i = 0; i < jobs.Count; i++)
        {
            HordeJob job = jobs[i];
            if (job.Batches is not null || !IsFollowed(job))
            {
                continue;
            }
            HordeJob? known = previous.FirstOrDefault(j => j.Id == job.Id && j.Batches is not null);
            bool stillValid = known is { State: HordeJobState.Complete } && job.State == HordeJobState.Complete;
            jobs[i] = stillValid ? known! : await client.GetJobAsync(job.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool IsFollowed(HordeJob job) =>
        settings.MatchesJob(job.Name, job.TemplateId ?? "") &&
        settings.MatchesUser(job.StartedByUserInfo?.Name, job.StartedByUserInfo?.Login, job.StartedByUserInfo?.Email);
}
