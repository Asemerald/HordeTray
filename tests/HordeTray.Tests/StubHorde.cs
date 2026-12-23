using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HordeTray.Tests;

/// <summary>A real HTTP server on localhost, so tests cover the actual network path.</summary>
public sealed class StubHorde : IDisposable
{
    private readonly HttpListener _listener = new();

    public StubHorde()
    {
        using (TcpListener probe = new(IPAddress.Loopback, 0))
        {
            probe.Start();
            Url = new Uri($"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/");
        }
        _listener.Prefixes.Add(Url.AbsoluteUri);
        _listener.Start();
        _ = ServeAsync();
    }

    public Uri Url { get; }

    /// <summary>Answers by path and query, e.g. "/api/v1/jobs/42".</summary>
    public ConcurrentDictionary<string, (int Status, string Body)> Answers { get; } = new();

    public ConcurrentQueue<(string Method, string Path, string? Authorization)> Requests { get; } = new();

    public void Jobs(string stream, int count, params string[] jobs) =>
        Answers[$"/api/v1/jobs?streamId={stream}&count={count}"] = (200, $"[{string.Join(',', jobs)}]");

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            string path = context.Request.RawUrl!;
            Requests.Enqueue((context.Request.HttpMethod, path, context.Request.Headers["Authorization"]));
            (int status, string body) = Answers.GetValueOrDefault(path, (404, "{}"));
            context.Response.StatusCode = status;
            if (status is >= 300 and < 400)
            {
                context.Response.RedirectLocation = body;
            }
            context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
        }
    }

    public void Dispose() => _listener.Close();
}
