namespace MusicAssistantAlexaBridge.DTOs;

public sealed record DeviceMappingDto(
    string DeviceId,
    string FriendlyName,
    string PlayerId,
    DateTime LastSeenUtc,
    string? Locale = null);
