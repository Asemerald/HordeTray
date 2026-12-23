using HordeTray.Settings;

namespace HordeTray.Monitoring;

public sealed record JobNotification(JobSummary Job, string Result, string Title, string Text);

/// <summary>Compares successive polls and decides what is worth a Windows notification.</summary>
public sealed class JobNotifier(AppSettings settings)
{
    private sealed record Seen(bool Active, bool Failed);

    private readonly Dictionary<string, Seen> _seen = [];
    private readonly Dictionary<string, DateTimeOffset> _newest = [];

    public IReadOnlyList<JobNotification> Observe(MonitorSnapshot snapshot)
    {
        if (snapshot.Connection != ConnectionState.Online)
        {
            return [];
        }

        List<JobNotification> notifications = [];
        foreach (IGrouping<string, JobSummary> stream in snapshot.Jobs.GroupBy(j => j.StreamId))
        {
            // What already happened before HordeTray was watching is not news.
            bool firstTime = !_newest.TryGetValue(stream.Key, out DateTimeOffset newest);
            foreach (JobSummary job in stream)
            {
                Seen? before = _seen.GetValueOrDefault(job.Id);
                bool watched = before is not null || (!firstTime && job.CreateTime > newest);
                if (watched && GetResult(job, before) is string result && settings.Notifies(result))
                {
                    notifications.Add(Describe(job, result));
                }
                _seen[job.Id] = new Seen(job.IsActive, job.HasFailed);
            }
            _newest[stream.Key] = stream.Max(j => j.CreateTime) is var latest && latest > newest ? latest : newest;
        }

        HashSet<string> current = [.. snapshot.Jobs.Select(j => j.Id)];
        foreach (string id in _seen.Keys.Where(id => !current.Contains(id)).ToArray())
        {
            _seen.Remove(id);
        }
        return notifications;
    }

    private static string? GetResult(JobSummary job, Seen? before)
    {
        // A failure is announced once, as soon as a step breaks: not again when the job ends.
        if (job.HasFailed && job.Status != JobStatus.Aborted)
        {
            return before is { Failed: true } ? null : "failure";
        }
        bool justFinished = !job.IsActive && before is not { Active: false };
        return (justFinished, job.Status) switch
        {
            (true, JobStatus.Success) => "success",
            (true, JobStatus.Warnings) => "warnings",
            _ => null,
        };
    }

    private static JobNotification Describe(JobSummary job, string result)
    {
        string title = result switch
        {
            "failure" => $"{job.Name} failed",
            "warnings" => $"{job.Name} finished with warnings",
            _ => $"{job.Name} succeeded",
        };
        string where = job.Change is int change ? $"{job.StreamId}, CL {change}" : job.StreamId;
        string text = result == "failure" && job.FailedStep is string step ? $"{step}\n{where}" : where;
        return new JobNotification(job, result, title, text);
    }
}
