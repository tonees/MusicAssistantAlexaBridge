using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IMusicAssistantClient
{
    bool IsConfigured { get; }
    Task<bool> SendPlayerCommandAsync(string playerId, string command, CancellationToken cancellationToken = default);
    Task<MusicAssistantQueueProbeResult> GetActiveQueueAsync(string playerId, CancellationToken cancellationToken = default);
    Task<bool> ResumeQueueAsync(string queueId, CancellationToken cancellationToken = default);
    Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>?> GetPlayersAsync(CancellationToken cancellationToken = default);
}
