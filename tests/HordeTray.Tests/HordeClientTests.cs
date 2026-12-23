using HordeTray.Horde;
using HordeTray.Monitoring;

namespace HordeTray.Tests;

public sealed class HordeClientTests : IDisposable
{
    private readonly StubHorde _server = new();

    public void Dispose() => _server.Dispose();

    // Field names and value formats follow Horde 5.7 (camelCase, enums as strings, IDs as strings).
    private const string RealisticJob = """
        {
          "id": "65f1c0ffee65f1c0ffee65f1", "name": "Nightly Cook", "streamId": "main", "templateId": "nightly-cook",
          "change": 48213, "commitId": { "name": "48213", "order": 48213 }, "priority": "Normal", "autoSubmit": false,
          "startedByUserInfo": { "id": "1", "name": "Ada Lovelace", "email": "ada@example.com", "login": "ada" },
          "createTime": "2026-01-05T10:00:00Z", "state": "Running", "labels": [], "somethingNew": { "a": [1, 2] },
          "batches": [{
            "id": "0001", "groupIdx": 1, "agentType": "Win64", "state": "Running", "error": "None", "startTime": "2026-01-05T10:01:00Z",
            "steps": [
              { "id": "0001", "nodeIdx": 0, "name": "Compile", "state": "Completed", "outcome": "Success", "startTime": "2026-01-05T10:01:00Z", "finishTime": "2026-01-05T10:05:00Z" },
              { "id": "0002", "nodeIdx": 1, "name": "Cook", "state": "Running", "outcome": "Success", "startTime": "2026-01-05T10:05:00Z" },
              { "id": "0003", "nodeIdx": 2, "name": "Package", "state": "StateFromTheFuture", "outcome": "Unspecified" }
            ]
          }]
        }
        """;

    [Fact]
    public async Task Reads_jobs_with_get_requests_and_a_bearer_token()
    {
        _server.Jobs("main", 10, RealisticJob);
        using HordeClient client = new(_server.Url, "abc");

        HordeJob job = Assert.Single(await client.GetJobsAsync("main", 10, default));
        JobSummary summary = JobSummary.From(job);

        Assert.Equal("Nightly Cook", summary.Name);
        Assert.Equal(48213, summary.Change);
        Assert.Equal("Ada Lovelace", summary.StartedBy);
        Assert.Equal("Cook", summary.CurrentStep);
        Assert.Equal([StepStatus.Success, StepStatus.Running, StepStatus.Pending], summary.Steps);
        Assert.Equal(new DateTimeOffset(2026, 1, 5, 10, 1, 0, TimeSpan.Zero), summary.StartTime);
        Assert.Equal(("GET", "/api/v1/jobs?streamId=main&count=10", "Bearer abc"), Assert.Single(_server.Requests));
    }

    [Fact]
    public async Task Sends_no_authorization_without_a_token()
    {
        _server.Jobs("main", 10);
        using HordeClient client = new(_server.Url, token: null);

        await client.GetJobsAsync("main", 10, default);

        Assert.Null(Assert.Single(_server.Requests).Authorization);
    }

    [Theory]
    [InlineData(401, "token")]
    [InlineData(403, "stream \"main\"")]
    [InlineData(404, "stream \"main\"")]
    [InlineData(503, "503")]
    public async Task Explains_http_errors(int status, string mention)
    {
        _server.Answers["/api/v1/jobs?streamId=main&count=10"] = (status, "{}");
        using HordeClient client = new(_server.Url, "super-secret");

        HordeException error = await Assert.ThrowsAsync<HordeException>(() => client.GetJobsAsync("main", 10, default));

        Assert.Contains(mention, error.Message);
        Assert.DoesNotContain("super-secret", error.ToString());
    }

    [Fact]
    public async Task Never_follows_a_redirect_with_the_token()
    {
        using StubHorde elsewhere = new();
        _server.Answers["/api/v1/jobs?streamId=main&count=10"] = (302, elsewhere.Url.AbsoluteUri);
        using HordeClient client = new(_server.Url, "abc");

        await Assert.ThrowsAsync<HordeException>(() => client.GetJobsAsync("main", 10, default));

        Assert.Empty(elsewhere.Requests);
    }

    [Fact]
    public async Task Explains_an_answer_that_is_not_horde()
    {
        _server.Answers["/api/v1/jobs?streamId=main&count=10"] = (200, "<html></html>");
        using HordeClient client = new(_server.Url, null);

        HordeException error = await Assert.ThrowsAsync<HordeException>(() => client.GetJobsAsync("main", 10, default));

        Assert.Contains("serverUrl", error.Message);
    }

    [Fact]
    public async Task Explains_an_unreachable_server()
    {
        Uri url = _server.Url;
        _server.Dispose();
        using HordeClient client = new(url, null);

        HordeException error = await Assert.ThrowsAsync<HordeException>(() => client.GetJobsAsync("main", 10, default));

        Assert.Contains("cannot be reached", error.Message);
    }

    [Fact]
    public async Task Escapes_ids_coming_from_settings_or_the_server()
    {
        using HordeClient client = new(_server.Url, null);

        await Assert.ThrowsAsync<HordeException>(() => client.GetJobsAsync("a&count=9 b", 10, default));

        Assert.Equal("/api/v1/jobs?streamId=a%26count%3D9%20b&count=10", Assert.Single(_server.Requests).Path);
        Assert.Equal("http://horde/sub/job/..%2F..%2Fx", HordeClient.GetJobPage(new Uri("http://horde/sub/"), "../../x").AbsoluteUri);
    }
}
