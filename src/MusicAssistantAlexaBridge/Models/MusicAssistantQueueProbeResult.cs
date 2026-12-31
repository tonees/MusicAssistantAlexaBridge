namespace MusicAssistantAlexaBridge.Models;

public sealed record MusicAssistantQueueProbeResult(
    bool IsReachable,
    string? QueueId,
    bool HasItems);
