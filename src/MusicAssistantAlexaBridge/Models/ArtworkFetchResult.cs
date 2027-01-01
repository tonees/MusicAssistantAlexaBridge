namespace MusicAssistantAlexaBridge.Models;

public sealed record ArtworkFetchResult(
    ArtworkFetchStatus Status,
    byte[]? Content = null,
    string? ContentType = null);
