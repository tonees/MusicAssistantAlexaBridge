namespace MusicAssistantAlexaBridge.DTOs;

public sealed record InvocationLogDto(
    DateTime TimestampUtc,
    string RequestType,
    string? IntentName,
    string? DeviceId,
    string Result);
