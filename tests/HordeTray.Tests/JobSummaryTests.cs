using HordeTray.Horde;
using HordeTray.Monitoring;

namespace HordeTray.Tests;

public sealed class JobSummaryTests
{
    private static HordeStep Step(int node, HordeStepState state, HordeStepOutcome outcome = HordeStepOutcome.Unspecified) =>
        new() { NodeIdx = node, Name = $"Step {node}", State = state, Outcome = outcome };

    private static HordeBatch Batch(int group, HordeBatchState state, params HordeStep[] steps) =>
        new() { GroupIdx = group, State = state, Steps = steps };

    private static JobSummary Summarize(HordeJobState state, params HordeBatch[] batches) =>
        JobSummary.From(new HordeJob { Id = "1", Name = "Job", StreamId = "main", State = state, Batches = batches });

    private static readonly HordeStep s_ok = Step(0, HordeStepState.Completed, HordeStepOutcome.Success);

    [Fact]
    public void Running_job_reports_progress_and_current_step()
    {
        JobSummary job = Summarize(HordeJobState.Running, Batch(0, HordeBatchState.Running,
            s_ok, Step(1, HordeStepState.Running, HordeStepOutcome.Success), Step(2, HordeStepState.Running), Step(3, HordeStepState.Waiting)));

        Assert.Equal(JobStatus.Running, job.Status);
        Assert.Equal("Step 1 +1", job.CurrentStep);
        Assert.Equal(0.25, job.Progress);
        Assert.Equal([StepStatus.Success, StepStatus.Running, StepStatus.Running, StepStatus.Pending], job.Steps);
    }

    [Fact]
    public void Job_waiting_for_an_agent_is_queued() =>
        Assert.Equal(JobStatus.Queued, Summarize(HordeJobState.Running,
            Batch(0, HordeBatchState.Ready, Step(0, HordeStepState.Ready))).Status);

    [Fact]
    public void Running_job_with_a_broken_step_has_already_failed()
    {
        JobSummary job = Summarize(HordeJobState.Running, Batch(0, HordeBatchState.Running,
            Step(0, HordeStepState.Completed, HordeStepOutcome.Failure), Step(1, HordeStepState.Running)));

        Assert.Equal(JobStatus.Running, job.Status);
        Assert.True(job.HasFailed);
        Assert.Equal("Step 0", job.FailedStep);
    }

    [Fact]
    public void Only_the_latest_attempt_of_a_step_counts()
    {
        JobSummary job = Summarize(HordeJobState.Complete,
            Batch(0, HordeBatchState.Complete, Step(0, HordeStepState.Completed, HordeStepOutcome.Failure)),
            Batch(0, HordeBatchState.Complete, s_ok));

        Assert.Equal(JobStatus.Success, job.Status);
        Assert.False(job.HasFailed);
        Assert.Single(job.Steps);
    }

    [Fact]
    public void Warnings_do_not_hide_a_failure()
    {
        HordeStep warning = Step(1, HordeStepState.Completed, HordeStepOutcome.Warnings);

        Assert.Equal(JobStatus.Warnings, Summarize(HordeJobState.Complete, Batch(0, HordeBatchState.Complete, s_ok, warning)).Status);
        Assert.Equal(JobStatus.Failure, Summarize(HordeJobState.Complete, Batch(0, HordeBatchState.Complete, warning,
            Step(2, HordeStepState.Completed, HordeStepOutcome.Failure))).Status);
    }

    [Theory]
    [InlineData("NoAgentsOnline", "Failure")]
    [InlineData("LostConnection", "Failure")]
    [InlineData("Cancelled", "Aborted")]
    [InlineData("NoLongerNeeded", "Success")]
    public void Batch_that_never_ran_its_steps(string error, string expected)
    {
        HordeBatch batch = Batch(0, HordeBatchState.Complete, Step(0, HordeStepState.Skipped)) with
        {
            Error = Enum.Parse<HordeBatchError>(error),
        };

        Assert.Equal(Enum.Parse<JobStatus>(expected), Summarize(HordeJobState.Complete, batch).Status);
    }

    [Fact]
    public void Job_aborted_by_someone_is_not_a_failure() =>
        Assert.Equal(JobStatus.Aborted, JobSummary.From(new HordeJob
        {
            State = HordeJobState.Complete,
            AbortedByUserInfo = new HordeUser("1", "Ada", null, null),
            Batches = [Batch(0, HordeBatchState.Complete, Step(0, HordeStepState.Aborted, HordeStepOutcome.Failure))],
        }).Status);

    [Fact]
    public void Job_without_steps_does_not_crash()
    {
        JobSummary job = JobSummary.From(new HordeJob { State = HordeJobState.Running });

        Assert.Equal(JobStatus.Queued, job.Status);
        Assert.Equal(0, job.Progress);
    }

    [Fact]
    public void Health_follows_the_latest_result_of_each_kind_of_job()
    {
        static JobSummary Job(string template, int minute, JobStatus status) => new()
        {
            Id = $"{template}{minute}", Name = template, TemplateId = template, StreamId = "main", Status = status,
            HasFailed = status == JobStatus.Failure, CreateTime = DateTimeOffset.UnixEpoch.AddMinutes(minute),
        };
        static Health Of(params JobSummary[] jobs) => new MonitorSnapshot(ConnectionState.Online, jobs, [], null).Health;

        Assert.Equal(Health.Unknown, Of());
        Assert.Equal(Health.Good, Of(Job("cook", 2, JobStatus.Success), Job("cook", 1, JobStatus.Failure)));
        Assert.Equal(Health.Bad, Of(Job("cook", 2, JobStatus.Success), Job("tests", 1, JobStatus.Failure)));
        Assert.Equal(Health.Bad, Of(Job("cook", 2, JobStatus.Aborted), Job("cook", 1, JobStatus.Failure)));
        Assert.Equal(Health.Warnings, Of(Job("cook", 2, JobStatus.Running), Job("cook", 1, JobStatus.Warnings)));
    }
}
