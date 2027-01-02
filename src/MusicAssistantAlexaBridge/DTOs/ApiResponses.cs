using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record StatusResponseDto(string Status);

public sealed record PushUrlResponseDto(
    string Status,
    string StreamUrl,
    string? Warning);

public sealed record AlexaIntentDefinitionDto(
    string Intent,
    IReadOnlyList<string> Utterances);

public sealed record AlexaIntentsResponseDto(
    string Locale,
    string InvocationName,
    IReadOnlyList<AlexaIntentDefinitionDto> Intents);

public sealed record SetupLocaleModelDto(
    string Locale,
    string Label,
    string ModelJson);

public sealed record SetupResponseDto(
    string EndpointUrl,
    bool SkillConfigured,
    string ModelJson,
    IReadOnlyList<SetupLocaleModelDto> Locales);

public sealed record MusicAssistantPlayerOptionDto(
    string PlayerId,
    string Name);

public sealed record MusicAssistantPlayerStateDto(
    string PlayerId,
    string? Name,
    string? Title,
    string? Artist,
    string? Album,
    string? ImageUrl);

public sealed record DevicePlaybackSummaryDto(
    DevicePlaybackStatus Status,
    DateTime UpdatedAtUtc,
    string? Title,
    string? Artist,
    string? Album,
    string? ImageUrl,
    string? StreamUrl);

public sealed record DeviceResponseDto(
    string DeviceId,
    string FriendlyName,
    string PlayerId,
    DateTime LastSeenUtc,
    DevicePlaybackSummaryDto? Playback,
    bool? PlayerVerified = null);

public sealed record DashboardSkillSummaryDto(
    bool Configured,
    string? Endpoint);

public sealed record DashboardStreamSummaryDto(
    string? Title,
    string? Artist,
    string? Album,
    string? ImageUrl,
    string? Host,
    string? StreamUrl,
    DateTime? UpdatedAtUtc);

public sealed record DashboardMusicAssistantStatusDto(
    bool Configured,
    bool Reachable,
    bool StreamHostnameConfigured = false);

public sealed record DashboardHomeAssistantStatusDto(bool Configured);

public sealed record DashboardInvocationDto(
    DateTime TimestampUtc,
    string RequestType,
    string? IntentName,
    string Result);

public sealed record DashboardResponseDto(
    bool SignatureVerified,
    int RefreshIntervalSeconds,
    DashboardSkillSummaryDto Skill,
    DashboardStreamSummaryDto? Stream,
    DashboardMusicAssistantStatusDto MusicAssistantApi,
    DashboardHomeAssistantStatusDto HomeAssistant,
    IReadOnlyList<DashboardInvocationDto> Invocations);
