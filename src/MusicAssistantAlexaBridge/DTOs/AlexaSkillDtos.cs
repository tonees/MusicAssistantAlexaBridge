using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record AlexaSkillRequestDto(
    AlexaContextDto? Context,
    AlexaSessionDto? Session,
    AlexaRequestBodyDto? Request);

public sealed record AlexaContextDto(
    [property: JsonPropertyName("System")] AlexaSystemDto? System);

public sealed record AlexaSystemDto(
    AlexaApplicationDto? Application,
    AlexaDeviceDto? Device);

public sealed record AlexaSessionDto(
    AlexaApplicationDto? Application);

public sealed record AlexaApplicationDto(
    string? ApplicationId);

public sealed record AlexaDeviceDto(
    string? DeviceId,
    Dictionary<string, JsonElement>? SupportedInterfaces = null);

public sealed record AlexaErrorDto(
    string? Type,
    string? Message);

public sealed record AlexaRequestBodyDto(
    string? Type,
    string? Timestamp,
    string? Locale,
    string? Token,
    long? OffsetInMilliseconds,
    AlexaIntentDto? Intent,
    AlexaErrorDto? Error = null);

public sealed record AlexaIntentDto(
    string? Name);

public sealed record AlexaSkillResponseDto(
    string Version,
    AlexaResponseBodyDto Response);

public sealed record AlexaResponseBodyDto(
    bool? ShouldEndSession = null,
    AlexaOutputSpeechDto? OutputSpeech = null,
    IReadOnlyList<object>? Directives = null);

public sealed record AlexaOutputSpeechDto(
    string Type,
    string Text);

public sealed record AlexaAudioPlayerPlayDirectiveDto(
    string Type,
    string PlayBehavior,
    AlexaAudioItemDto AudioItem);

public sealed record AlexaAudioItemDto(
    AlexaAudioStreamDto Stream,
    AlexaAudioMetadataDto Metadata);

public sealed record AlexaAudioStreamDto(
    string Token,
    string Url,
    long OffsetInMilliseconds,
    string? ExpectedPreviousToken = null);

public sealed record AlexaAudioMetadataDto(
    string Title,
    string Subtitle,
    AlexaImageSourcesDto? Art = null);

public sealed record AlexaImageSourcesDto(
    IReadOnlyList<AlexaImageSourceDto> Sources);

public sealed record AlexaImageSourceDto(
    string Url);

public sealed record AlexaAudioPlayerStopDirectiveDto(
    string Type);
