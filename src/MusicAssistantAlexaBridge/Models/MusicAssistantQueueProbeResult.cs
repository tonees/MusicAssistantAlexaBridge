namespace MusicAssistantAlexaBridge.Models;

public sealed record MusicAssistantQueueProbeResult(
    MusicAssistantQueueProbeStatus Status,
    string? QueueId = null,
    int? CurrentIndex = null);
