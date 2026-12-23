using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace HordeTray.Horde;

/// <summary>A failed Horde request, worded for the user. Never contains the token.</summary>
public sealed class HordeException(string message, HttpStatusCode? status = null, Exception? inner = null) : Exception(message, inner)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Read-only access to a Horde server. This is the only class that knows Horde's URLs.</summary>
public sealed class HordeClient : IDisposable
{
    private const int MaxResponseBytes = 32 * 1024 * 1024;

    private readonly HttpClient _http;

    public HordeClient(Uri server, string? token, HttpMessageHandler? handler = null)
    {
        // Redirects are not followed: Horde's API never needs one, a login page or a captive portal does.
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            BaseAddress = server,
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = MaxResponseBytes,
        };
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue("HordeTray")));
        if (token is not null)
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    /// <summary>The newest jobs of a stream.</summary>
    public async Task<IReadOnlyList<HordeJob>> GetJobsAsync(string streamId, int count, CancellationToken cancellationToken)
    {
        string path = $"api/v1/jobs?streamId={Uri.EscapeDataString(streamId)}&count={count}";
        return await GetAsync<List<HordeJob>>(path, $"stream \"{streamId}\"", cancellationToken).ConfigureAwait(false);
    }

    public Task<HordeJob> GetJobAsync(string jobId, CancellationToken cancellationToken) =>
        GetAsync<HordeJob>($"api/v1/jobs/{Uri.EscapeDataString(jobId)}", "this job", cancellationToken);

    /// <summary>The dashboard page of a job.</summary>
    public static Uri GetJobPage(Uri server, string jobId) => new(server, $"job/{Uri.EscapeDataString(jobId)}");

    private async Task<T> GetAsync<T>(string path, string subject, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HordeException(Describe(response.StatusCode, subject), response.StatusCode);
            }
            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<T>(body, HordeJson.Options, cancellationToken).ConfigureAwait(false)
                ?? throw new HordeException("The server sent an empty answer.");
        }
        catch (JsonException ex)
        {
            throw new HordeException("The answer is not Horde data. Check \"serverUrl\".", inner: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new HordeException(DescribeNetwork(ex), inner: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HordeException("The server did not answer in time.", inner: ex);
        }
    }

    private static string Describe(HttpStatusCode status, string subject) => (int)status switch
    {
        301 or 308 => "The server moved to another address. Update \"serverUrl\".",
        >= 300 and < 400 or 401 => "Horde asks for a sign-in. Set a valid token from the tray menu.",
        403 => $"Your account cannot read {subject}.",
        404 => $"Horde does not know {subject}.",
        429 => "Horde is receiving too many requests.",
        >= 500 => $"The Horde server has a problem (error {(int)status}).",
        _ => $"Horde refused the request for {subject} (error {(int)status}).",
    };

    private static string DescribeNetwork(HttpRequestException ex) => ex.HttpRequestError switch
    {
        HttpRequestError.NameResolutionError => "The server name cannot be found on this network.",
        HttpRequestError.SecureConnectionError => "The server's HTTPS certificate is not trusted.",
        HttpRequestError.ConfigurationLimitExceeded => "The answer from the server is too large.",
        _ => "The server cannot be reached.",
    };

    public void Dispose() => _http.Dispose();
}
