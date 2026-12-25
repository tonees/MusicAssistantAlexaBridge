namespace MusicAssistantAlexaBridge.DTOs;

public sealed record DevicePlaybackDto(
    StreamPayloadDto Stream,
    string Status,
    DateTime UpdatedAtUtc);
