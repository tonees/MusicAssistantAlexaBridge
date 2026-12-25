using MusicAssistantAlexaBridge.Abstractions;

namespace MusicAssistantAlexaBridge.Services;

public sealed class StateStoreInitializer(IDeviceStoreLifecycle deviceStoreLifecycle) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        deviceStoreLifecycle.InitializeAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
