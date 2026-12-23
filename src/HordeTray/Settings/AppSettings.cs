using System.IO.Enumeration;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HordeTray.Settings;

/// <summary>A problem in settings.json, worded for the person editing the file.</summary>
public sealed class SettingsException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Everything the user can configure. Mirrors settings.json one to one.</summary>
public sealed record AppSettings
{
    private static readonly string[] s_notifyValues = ["success", "warnings", "failure"];

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
    };

    public string ServerUrl { get; init; } = "";
    public IReadOnlyList<string> Streams { get; init; } = [];
    public IReadOnlyList<string> Jobs { get; init; } = [];
    public IReadOnlyList<string> ExcludeJobs { get; init; } = [];
    public IReadOnlyList<string> StartedBy { get; init; } = [];
    public IReadOnlyList<string> NotifyOn { get; init; } = s_notifyValues;
    public int MaxJobsPerStream { get; init; } = 10;
    public int ActivePollSeconds { get; init; } = 5;
    public int IdlePollSeconds { get; init; } = 30;

    [JsonIgnore]
    public Uri? Server { get; private init; }

    [JsonIgnore]
    public bool IsConfigured => Server is not null && Streams.Count > 0;

    /// <summary>The file written on first launch. The comments are the documentation.</summary>
    public const string Template = """
        {
          // Address of your Horde server, e.g. "https://horde.example.com" or "http://build-server:5000"
          "serverUrl": "",

          // Stream IDs to follow, as shown in the dashboard address bar: /stream/<id>
          "streams": [],

          // Jobs to follow, by name or template ID. * and ? are wildcards. Empty = every job.
          // Example: ["Nightly*", "*Cook*"]
          "jobs": [],

          // Jobs to ignore, same syntax. Wins over "jobs".
          "excludeJobs": [],

          // Only jobs started by these people (name, login or email). Empty = everybody.
          "startedBy": [],

          // Which results show a Windows notification: "success", "warnings", "failure"
          "notifyOn": ["success", "warnings", "failure"],

          // How many jobs to list for each stream (1 to 50)
          "maxJobsPerStream": 10,

          // Seconds between two checks while a job is active / when nothing is running
          "activePollSeconds": 5,
          "idlePollSeconds": 30
        }

        """;

    /// <exception cref="SettingsException">The text is not a valid configuration.</exception>
    public static AppSettings Parse(string json)
    {
        AppSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, s_json)
                ?? throw new SettingsException("settings.json is empty.");
        }
        catch (JsonException ex)
        {
            string where = ex.LineNumber is long line ? $" (line {line + 1})" : "";
            string what = ex.Path is { Length: > 2 } path ? $" Check \"{path[2..]}\"." : "";
            throw new SettingsException($"settings.json is not valid{where}.{what}", ex);
        }

        CheckRange(settings.MaxJobsPerStream, 1, 50, "maxJobsPerStream");
        CheckRange(settings.ActivePollSeconds, 2, 3600, "activePollSeconds");
        CheckRange(settings.IdlePollSeconds, 2, 3600, "idlePollSeconds");

        foreach (string value in settings.NotifyOn)
        {
            if (!s_notifyValues.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                throw new SettingsException($"\"notifyOn\" does not know \"{value}\". Use success, warnings or failure.");
            }
        }

        return settings with
        {
            Server = ParseServer(settings.ServerUrl),
            Streams = [.. settings.Streams.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
        };
    }

    /// <summary>Applies the "jobs" and "excludeJobs" patterns.</summary>
    public bool MatchesJob(string name, string templateId)
    {
        bool Matches(string pattern) =>
            FileSystemName.MatchesSimpleExpression(pattern, name) ||
            FileSystemName.MatchesSimpleExpression(pattern, templateId);

        return (Jobs.Count == 0 || Jobs.Any(Matches)) && !ExcludeJobs.Any(Matches);
    }

    /// <summary>Applies the "startedBy" list to any of the names Horde knows a user by.</summary>
    public bool MatchesUser(params IEnumerable<string?> identities) =>
        StartedBy.Count == 0 || identities.Any(id => id is not null && StartedBy.Contains(id, StringComparer.OrdinalIgnoreCase));

    public bool Notifies(string result) => NotifyOn.Contains(result, StringComparer.OrdinalIgnoreCase);

    private static Uri? ParseServer(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new SettingsException("\"serverUrl\" must start with http:// or https://.");
        }
        if (uri.UserInfo.Length > 0)
        {
            throw new SettingsException("\"serverUrl\" must not contain a user name or password.");
        }
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            throw new SettingsException("\"serverUrl\" must be the address of the server only.");
        }
        return uri.AbsolutePath.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    private static void CheckRange(int value, int min, int max, string name)
    {
        if (value < min || value > max)
        {
            throw new SettingsException($"\"{name}\" must be between {min} and {max}.");
        }
    }
}
