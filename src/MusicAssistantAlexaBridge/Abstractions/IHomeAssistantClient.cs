using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IHomeAssistantClient
{
    bool IsConfigured { get; }
    bool TryGetService(string? command, out string service);
    Task<HomeAssistantCommandResult> SendPlayerCommandAsync(
        string service,
        string playerId,
        double? volumeLevel = null,
        CancellationToken cancellationToken = default);
}
