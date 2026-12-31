using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record DevicePlaybackDto(
    StreamPayloadDto Stream,
    DevicePlaybackStatus Status,
    DateTime UpdatedAtUtc);
