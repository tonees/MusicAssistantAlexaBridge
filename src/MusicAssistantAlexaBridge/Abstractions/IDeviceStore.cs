using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IDeviceStore
{
    Task TouchDeviceAsync(string? deviceId, CancellationToken cancellationToken = default);
    Task UpsertDeviceAsync(string deviceId, string friendlyName, string playerId, CancellationToken cancellationToken = default);
    Task RemoveDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
    Task<DeviceMappingDto?> GetDeviceAsync(string? deviceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceMappingDto>> GetAllDevicesAsync(CancellationToken cancellationToken = default);
}
