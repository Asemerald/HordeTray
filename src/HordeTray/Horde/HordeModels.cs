using System.Text.Json;
using System.Text.Json.Serialization;

namespace HordeTray.Horde;

// The subset of Horde's job JSON that HordeTray reads. Unknown fields are ignored.

public enum HordeJobState { Waiting, Running, Complete }

public enum HordeBatchState { Waiting, Ready, Starting, Running, Stopping, Complete }

public enum HordeBatchError
{
    None, UnknownStream, UnknownAgentType, UnknownPool, NoAgentsInPool, NoAgentsOnline, UnknownWorkspace,
    Cancelled, LostConnection, Incomplete, ExecutionError, UnknownShelf, NoLongerNeeded, SyncingFailed,
}

public enum HordeStepState { Unspecified, Waiting, Ready, Skipped, Running, Completed, Aborted }

public enum HordeStepOutcome { Unspecified, Failure, Warnings, Success }

public sealed record HordeUser(string? Id, string? Name, string? Email, string? Login);

public sealed record HordeStep
{
    public int NodeIdx { get; init; }
    public string Name { get; init; } = "";
    public HordeStepState State { get; init; }
    public HordeStepOutcome Outcome { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public DateTimeOffset? FinishTime { get; init; }
}

public sealed record HordeBatch
{
    public int GroupIdx { get; init; }
    public HordeBatchState State { get; init; }
    public HordeBatchError Error { get; init; }
    public DateTimeOffset? StartTime { get; init; }
    public DateTimeOffset? FinishTime { get; init; }
    public IReadOnlyList<HordeStep>? Steps { get; init; }
}

public sealed record HordeJob
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string StreamId { get; init; } = "";
    public string? TemplateId { get; init; }
    public int? Change { get; init; }
    public HordeUser? StartedByUserInfo { get; init; }
    public HordeUser? AbortedByUserInfo { get; init; }
    public DateTimeOffset CreateTime { get; init; }
    public HordeJobState State { get; init; }
    public IReadOnlyList<HordeBatch>? Batches { get; init; }
}

/// <summary>Reads enums by name, and falls back to the default value for names added by newer Horde versions.</summary>
internal sealed class LenientEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return Enum.TryParse(reader.GetString(), ignoreCase: true, out T named) && Enum.IsDefined(named) ? named : default;
            case JsonTokenType.Number when reader.TryGetInt32(out int number):
                T value = (T)Enum.ToObject(typeof(T), number);
                return Enum.IsDefined(value) ? value : default;
            default:
                reader.Skip();
                return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

internal static class HordeJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters =
        {
            new LenientEnumConverter<HordeJobState>(),
            new LenientEnumConverter<HordeBatchState>(),
            new LenientEnumConverter<HordeBatchError>(),
            new LenientEnumConverter<HordeStepState>(),
            new LenientEnumConverter<HordeStepOutcome>(),
        },
    };
}
