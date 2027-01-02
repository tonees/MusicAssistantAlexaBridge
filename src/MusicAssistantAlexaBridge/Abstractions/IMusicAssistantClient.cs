using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IMusicAssistantClient
{
    bool IsConfigured { get; }
    Task<bool> SendPlayerCommandAsync(string playerId, MusicAssistantPlayerCommand command, CancellationToken cancellationToken = default);
    Task<MusicAssistantQueueProbeResult> GetActiveQueueAsync(string playerId, CancellationToken cancellationToken = default);
    Task<bool> ResumeQueueAsync(string queueId, CancellationToken cancellationToken = default);
    Task<bool> PlayQueueIndexAsync(string queueId, int index, CancellationToken cancellationToken = default);
    Task<bool> SetQueueRepeatAsync(string queueId, MusicAssistantRepeatMode repeatMode, CancellationToken cancellationToken = default);
    Task<bool> SetQueueShuffleAsync(string queueId, bool shuffleEnabled, CancellationToken cancellationToken = default);
    Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>?> GetPlayersAsync(CancellationToken cancellationToken = default);
    Task<ArtworkFetchResult> GetArtworkAsync(Uri artworkUri, CancellationToken cancellationToken = default);
}
