using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Serialization;

internal sealed record MusicAssistantSimpleCommandRequestDto(
    string Command);

internal sealed record MusicAssistantCommandRequestDto(
    string Command,
    MusicAssistantCommandArgsDto Args);

internal sealed record MusicAssistantCommandArgsDto(
    [property: JsonPropertyName("player_id")] string PlayerId);

internal sealed record MusicAssistantQueueCommandRequestDto(
    string Command,
    MusicAssistantQueueCommandArgsDto Args);

internal sealed record MusicAssistantQueueCommandArgsDto(
    [property: JsonPropertyName("queue_id")] string QueueId);

internal sealed record MusicAssistantPlayIndexRequestDto(
    string Command,
    MusicAssistantPlayIndexArgsDto Args);

internal sealed record MusicAssistantPlayIndexArgsDto(
    [property: JsonPropertyName("queue_id")] string QueueId,
    int Index);

internal sealed record MusicAssistantRepeatRequestDto(
    string Command,
    MusicAssistantRepeatArgsDto Args);

internal sealed record MusicAssistantRepeatArgsDto(
    [property: JsonPropertyName("queue_id")] string QueueId,
    [property: JsonPropertyName("repeat_mode")] string RepeatMode);

internal sealed record MusicAssistantShuffleRequestDto(
    string Command,
    MusicAssistantShuffleArgsDto Args);

internal sealed record MusicAssistantShuffleArgsDto(
    [property: JsonPropertyName("queue_id")] string QueueId,
    [property: JsonPropertyName("shuffle_enabled")] bool ShuffleEnabled);

internal sealed record HomeAssistantServiceRequestDto(
    [property: JsonPropertyName("entity_id")] string EntityId,
    [property: JsonPropertyName("volume_level"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? VolumeLevel = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(StreamPayloadDto))]
[JsonSerializable(typeof(AlexaIntentCommandDto))]
[JsonSerializable(typeof(UpsertDeviceRequestDto))]
[JsonSerializable(typeof(StatusResponseDto))]
[JsonSerializable(typeof(PushUrlResponseDto))]
[JsonSerializable(typeof(AlexaIntentsResponseDto))]
[JsonSerializable(typeof(AlexaLocalizationCatalog))]
[JsonSerializable(typeof(DevicePlaybackStatus))]
[JsonSerializable(typeof(IReadOnlyList<DeviceResponseDto>))]
[JsonSerializable(typeof(List<DeviceResponseDto>))]
[JsonSerializable(typeof(IReadOnlyList<MusicAssistantPlayerOptionDto>))]
[JsonSerializable(typeof(List<MusicAssistantPlayerOptionDto>))]
[JsonSerializable(typeof(DashboardResponseDto))]
[JsonSerializable(typeof(DiagnosticsResponseDto))]
[JsonSerializable(typeof(SetupResponseDto))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
[JsonSerializable(typeof(MusicAssistantSimpleCommandRequestDto))]
[JsonSerializable(typeof(MusicAssistantCommandRequestDto))]
[JsonSerializable(typeof(MusicAssistantQueueCommandRequestDto))]
[JsonSerializable(typeof(MusicAssistantPlayIndexRequestDto))]
[JsonSerializable(typeof(MusicAssistantRepeatRequestDto))]
[JsonSerializable(typeof(MusicAssistantShuffleRequestDto))]
[JsonSerializable(typeof(HomeAssistantServiceRequestDto))]
internal sealed partial class BridgeJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AlexaSkillRequestDto))]
[JsonSerializable(typeof(AlexaSkillResponseDto))]
[JsonSerializable(typeof(AlexaAudioPlayerPlayDirectiveDto))]
[JsonSerializable(typeof(AlexaAudioPlayerStopDirectiveDto))]
internal sealed partial class AlexaJsonContext : JsonSerializerContext;
