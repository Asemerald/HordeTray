using HordeTray.Horde;

namespace HordeTray.Monitoring;

public enum JobStatus { Queued, Running, Success, Warnings, Failure, Aborted }

public enum StepStatus { Pending, Running, Success, Warnings, Failure, Skipped }

/// <summary>One Horde job, reduced to what the tray needs to show.</summary>
public sealed record JobSummary
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string StreamId { get; init; }
    public string TemplateId { get; init; } = "";
    public int? Change { get; init; }
    public string? StartedBy { get; init; }
    public required JobStatus Status { get; init; }

    /// <summary>True as soon as one step failed, even if the rest of the job is still running.</summary>
    public bool HasFailed { get; init; }

    public IReadOnlyList<StepStatus> Steps { get; init; } = [];
    public string? CurrentStep { get; init; }
    public string? FailedStep { get; init; }
    public DateTimeOffset CreateTime { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public DateTimeOffset? FinishTime { get; init; }

    public bool IsActive => Status is JobStatus.Queued or JobStatus.Running;

    public int DoneSteps => Steps.Count(s => s is not (StepStatus.Pending or StepStatus.Running));

    public double Progress => Steps.Count == 0 ? 0 : (double)DoneSteps / Steps.Count;

    public static JobSummary From(HordeJob job)
    {
        IReadOnlyList<HordeBatch> batches = job.Batches ?? [];

        // A retry adds a new batch for the same group: only the latest attempt of each step counts.
        HordeStep[] steps = [.. batches
            .SelectMany(b => (b.Steps ?? []).Select(s => (Key: (b.GroupIdx, s.NodeIdx), Step: s)))
            .GroupBy(x => x.Key, x => x.Step)
            .Select(g => g.Last())];
        HordeBatch[] lastBatches = [.. batches.GroupBy(b => b.GroupIdx).Select(g => g.Last())];

        bool failed = steps.Any(s => s.Outcome == HordeStepOutcome.Failure) || lastBatches.Any(IsBroken);
        bool active = job.State != HordeJobState.Complete;
        HordeStep[] running = [.. steps.Where(s => s.State == HordeStepState.Running)];
        bool onAgent = running.Length > 0 || lastBatches.Any(b => b.State is HordeBatchState.Starting or HordeBatchState.Running);
        bool started = onAgent || steps.Any(s => s.State is HordeStepState.Completed or HordeStepState.Aborted);

        JobStatus status;
        if (active)
        {
            status = started ? JobStatus.Running : JobStatus.Queued;
        }
        else if (job.AbortedByUserInfo is not null)
        {
            status = JobStatus.Aborted;
        }
        else if (failed)
        {
            status = JobStatus.Failure;
        }
        else if (steps.Any(s => s.State == HordeStepState.Aborted) || lastBatches.Any(b => b.Error == HordeBatchError.Cancelled))
        {
            status = JobStatus.Aborted;
        }
        else
        {
            status = steps.Any(s => s.Outcome == HordeStepOutcome.Warnings) ? JobStatus.Warnings : JobStatus.Success;
        }

        return new JobSummary
        {
            Id = job.Id,
            Name = job.Name,
            StreamId = job.StreamId,
            TemplateId = job.TemplateId ?? "",
            Change = job.Change is > 0 ? job.Change : null,
            StartedBy = job.StartedByUserInfo?.Name ?? job.StartedByUserInfo?.Login,
            Status = status,
            HasFailed = failed,
            Steps = [.. steps.Select(ToStatus)],
            CurrentStep = running.Length switch
            {
                0 => null,
                1 => running[0].Name,
                _ => $"{running[0].Name} +{running.Length - 1}",
            },
            FailedStep = steps.FirstOrDefault(s => s.Outcome == HordeStepOutcome.Failure)?.Name,
            CreateTime = job.CreateTime,
            StartTime = batches.Min(b => b.StartTime),
            FinishTime = active ? null : batches.Max(b => b.FinishTime) ?? steps.Max(s => s.FinishTime),
        };
    }

    /// <summary>Batches can fail before running any step, for instance when no agent is online.</summary>
    private static bool IsBroken(HordeBatch batch) =>
        batch.State == HordeBatchState.Complete &&
        batch.Error is not (HordeBatchError.None or HordeBatchError.Cancelled or HordeBatchError.NoLongerNeeded);

    private static StepStatus ToStatus(HordeStep step) => step switch
    {
        { Outcome: HordeStepOutcome.Failure } => StepStatus.Failure,
        { State: HordeStepState.Running } => StepStatus.Running,
        { State: HordeStepState.Skipped or HordeStepState.Aborted } => StepStatus.Skipped,
        { State: HordeStepState.Completed, Outcome: HordeStepOutcome.Warnings } => StepStatus.Warnings,
        { State: HordeStepState.Completed } => StepStatus.Success,
        _ => StepStatus.Pending,
    };
}
