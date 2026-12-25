namespace MusicAssistantAlexaBridge.Abstractions;

public interface IDeviceStoreLifecycle
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default);
}
