using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IDeviceAutoPairer
{
    Task<string?> ResolveOrAutoPairPlayerIdAsync(
        string? deviceId,
        DeviceMappingDto? device,
        CancellationToken cancellationToken = default);
}
