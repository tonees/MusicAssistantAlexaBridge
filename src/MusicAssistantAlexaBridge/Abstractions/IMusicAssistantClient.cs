using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IMusicAssistantClient
{
    bool IsConfigured { get; }
    Task<bool> SendPlayerCommandAsync(string playerId, string command, CancellationToken cancellationToken = default);
    Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>?> GetPlayersAsync(CancellationToken cancellationToken = default);
}
