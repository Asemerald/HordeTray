using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using HordeTray.Monitoring;

namespace HordeTray.Ui;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

/// <summary>One line of the panel.</summary>
public sealed class JobRow(string id) : Observable
{
    private string _name = "", _detail = "", _where = "", _duration = "", _glyph = "", _statusText = "";
    private JobStatus _status;
    private IReadOnlyList<StepStatus> _steps = [];

    public string Id { get; } = id;
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string Where { get => _where; private set => Set(ref _where, value); }
    public string Duration { get => _duration; private set => Set(ref _duration, value); }
    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public JobStatus Status { get => _status; private set => Set(ref _status, value); }
    public IReadOnlyList<StepStatus> Steps { get => _steps; private set => Set(ref _steps, value); }

    public void Update(JobSummary job, DateTimeOffset now)
    {
        Name = job.Name;
        // A job that already broke looks broken, even while its other steps finish.
        Status = job.IsActive && job.HasFailed ? JobStatus.Failure : job.Status;
        Glyph = Status switch
        {
            JobStatus.Queued => "\uE823",
            JobStatus.Running => "\uE768",
            JobStatus.Success => "\uE73E",
            JobStatus.Warnings => "\uE7BA",
            JobStatus.Failure => "\uE711",
            _ => "\uE71A",
        };
        StatusText = Status.ToString();
        if (!job.Steps.SequenceEqual(Steps))
        {
            Steps = job.Steps;
        }
        Detail = Describe(job);
        Where = string.Join(" · ", new[] { job.StreamId, job.Change is int cl ? $"CL {cl}" : null, job.StartedBy }.OfType<string>());

        DateTimeOffset start = job.StartTime ?? job.CreateTime;
        Duration = job.IsActive
            ? FormatDuration(now - start)
            : job.FinishTime is DateTimeOffset end ? FormatAgo(now - end) : "";
    }

    private static string Describe(JobSummary job)
    {
        string count = $"{job.DoneSteps}/{job.Steps.Count}";
        return job switch
        {
            { Status: JobStatus.Queued } => "Waiting for an agent",
            { HasFailed: true, FailedStep: string step } => $"{step} failed",
            { HasFailed: true } => "Failed before running",
            { Status: JobStatus.Running, CurrentStep: string step } => $"{step} · {count}",
            { Status: JobStatus.Running } => $"Between two steps · {count}",
            { Status: JobStatus.Aborted } => "Aborted",
            { StartTime: DateTimeOffset start, FinishTime: DateTimeOffset end } =>
                $"{(job.Status == JobStatus.Warnings ? "Finished with warnings" : "Succeeded")} in {FormatDuration(end - start)}",
            _ => job.Status == JobStatus.Warnings ? "Finished with warnings" : "Succeeded",
        };
    }

    public static string FormatDuration(TimeSpan time)
    {
        // The clocks of the server and of this computer can differ a little.
        time = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes:00}m"
            : time.TotalMinutes >= 1 ? $"{time.Minutes}m {time.Seconds:00}s"
            : $"{time.Seconds}s";
    }

    public static string FormatAgo(TimeSpan time) =>
        time.TotalMinutes < 1 ? "just now"
        : time.TotalHours < 1 ? $"{(int)time.TotalMinutes} min ago"
        : time.TotalDays < 1 ? $"{(int)time.TotalHours} h ago"
        : $"{(int)time.TotalDays} d ago";
}

public sealed class PanelViewModel : Observable
{
    private string _headline = "", _connection = "", _problem = "", _emptyText = "";
    private bool _isOnline, _isEmpty = true;
    private MonitorSnapshot _snapshot = MonitorSnapshot.Empty(ConnectionState.Connecting);
    private string? _server, _notice;

    public ObservableCollection<JobRow> Rows { get; } = [];
    public string Headline { get => _headline; private set => Set(ref _headline, value); }
    public string Connection { get => _connection; private set => Set(ref _connection, value); }
    public string Problem { get => _problem; private set => Set(ref _problem, value); }
    public string EmptyText { get => _emptyText; private set => Set(ref _emptyText, value); }
    public bool IsOnline { get => _isOnline; private set => Set(ref _isOnline, value); }
    public bool IsEmpty { get => _isEmpty; private set => Set(ref _isEmpty, value); }

    /// <param name="snapshot">Latest poll.</param>
    /// <param name="server">Server name to display.</param>
    /// <param name="notice">A message that comes before connection problems, e.g. invalid settings.</param>
    /// <param name="now">Current time.</param>
    public void Update(MonitorSnapshot snapshot, string? server, string? notice, DateTimeOffset now)
    {
        (_snapshot, _server, _notice) = (snapshot, server, notice);

        for (int i = 0; i < snapshot.Jobs.Count; i++)
        {
            string id = snapshot.Jobs[i].Id;
            int at = -1;
            for (int j = i; j < Rows.Count && at < 0; j++)
            {
                at = Rows[j].Id == id ? j : -1;
            }
            if (at < 0)
            {
                Rows.Insert(i, new JobRow(id));
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }
        }
        while (Rows.Count > snapshot.Jobs.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }
        Tick(now);
    }

    /// <summary>Refreshes the texts that depend on the time.</summary>
    public void Tick(DateTimeOffset now)
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            Rows[i].Update(_snapshot.Jobs[i], now);
        }

        IsOnline = _snapshot.Connection == ConnectionState.Online;
        IsEmpty = Rows.Count == 0;
        Headline = Summarize(_snapshot);
        Problem = string.Join("\n", new[] { _notice }.Concat(_snapshot.Problems).OfType<string>());
        Connection = (_snapshot.Connection, _snapshot.UpdatedAt) switch
        {
            (ConnectionState.NotConfigured, _) => "Not connected",
            (ConnectionState.Connecting, _) => $"Connecting to {_server}",
            (ConnectionState.Online, DateTimeOffset at) => $"{_server} · {FormatUpdated(now - at)}",
            (_, DateTimeOffset at) => $"{_server} · last seen {JobRow.FormatAgo(now - at)}",
            _ => $"{_server} · offline",
        };
        EmptyText = _snapshot.Connection switch
        {
            ConnectionState.NotConfigured => "Add your server and streams in the settings file to start.",
            ConnectionState.Connecting => "Looking for jobs…",
            ConnectionState.Online => "No job matches your settings.",
            _ => "No job to show yet.",
        };
    }

    public static string Summarize(MonitorSnapshot snapshot)
    {
        int running = snapshot.Jobs.Count(j => j.Status == JobStatus.Running);
        int queued = snapshot.Jobs.Count(j => j.Status == JobStatus.Queued);
        return snapshot switch
        {
            { Connection: ConnectionState.NotConfigured } => "Setup needed",
            { Connection: ConnectionState.Connecting } => "Connecting",
            { Connection: ConnectionState.Offline } => "Horde is unreachable",
            _ when running > 0 => queued > 0 ? $"{running} running, {queued} queued" : $"{running} running",
            _ when queued > 0 => $"{queued} queued",
            { Health: Health.Bad } => "Something is broken",
            { Health: Health.Warnings } => "Done, with warnings",
            { Health: Health.Good } => "All good",
            _ => "Nothing to report",
        };
    }

    private static string FormatUpdated(TimeSpan age) =>
        age.TotalSeconds < 3 ? "updated just now" : $"updated {JobRow.FormatDuration(age)} ago";
}
