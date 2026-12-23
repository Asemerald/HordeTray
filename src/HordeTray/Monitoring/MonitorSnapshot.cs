namespace HordeTray.Monitoring;

public enum ConnectionState { NotConfigured, Connecting, Online, Offline }

/// <summary>What the icon shows when nothing is running.</summary>
public enum Health { Unknown, Good, Warnings, Bad }

/// <summary>Everything the UI needs, as of one poll.</summary>
public sealed record MonitorSnapshot(
    ConnectionState Connection,
    IReadOnlyList<JobSummary> Jobs,
    IReadOnlyList<string> Problems,
    DateTimeOffset? UpdatedAt)
{
    public static MonitorSnapshot Empty(ConnectionState connection, params string[] problems) => new(connection, [], problems, null);

    public IEnumerable<JobSummary> ActiveJobs => Jobs.Where(j => j.IsActive);

    /// <summary>Average progress of the running jobs, or null when nothing is running.</summary>
    public double? Progress => Jobs.Where(j => j.Status == JobStatus.Running).Select(j => (double?)j.Progress).Average();

    /// <summary>
    /// The worst current state: the latest result of each kind of job, plus running jobs that already failed.
    /// A build that broke and was fixed since does not keep the icon red.
    /// </summary>
    public Health Health
    {
        get
        {
            Health[] results = [.. Jobs
                .Where(j => j.Status != JobStatus.Aborted && (!j.IsActive || j.HasFailed))
                .GroupBy(j => (j.StreamId, j.TemplateId.Length > 0 ? j.TemplateId : j.Name))
                .Select(g => g.MaxBy(j => j.CreateTime)!)
                .Select(j => j.HasFailed ? Health.Bad : j.Status == JobStatus.Warnings ? Health.Warnings : Health.Good)];
            return results.DefaultIfEmpty(Health.Unknown).Max();
        }
    }
}
