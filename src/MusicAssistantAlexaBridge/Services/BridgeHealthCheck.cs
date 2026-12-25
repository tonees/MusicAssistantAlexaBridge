using Microsoft.Extensions.Diagnostics.HealthChecks;
using MusicAssistantAlexaBridge.Abstractions;

namespace MusicAssistantAlexaBridge.Services;

public sealed class BridgeHealthCheck(IDeviceStoreLifecycle deviceStoreLifecycle) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var healthy = await deviceStoreLifecycle.CheckHealthAsync(cancellationToken);
            return healthy
                ? HealthCheckResult.Healthy("Device store is initialized and data directory is accessible.")
                : HealthCheckResult.Unhealthy("Device store is not initialized.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Device store health check failed.", ex);
        }
    }
}
