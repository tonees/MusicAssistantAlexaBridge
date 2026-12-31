using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Tests;

internal sealed class InMemoryDeviceStore(TimeProvider? timeProvider = null) : IDeviceStore
{
    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, DeviceMappingDto> _devices = new(StringComparer.Ordinal);

    public Task TouchDeviceAsync(
        string? deviceId,
        string? locale = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Task.CompletedTask;

        var normalizedLocale = string.IsNullOrWhiteSpace(locale) ? null : locale.Trim();
        lock (_lock)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            _devices[deviceId] = _devices.TryGetValue(deviceId, out var existing)
                ? existing with { LastSeenUtc = now, Locale = normalizedLocale ?? existing.Locale }
                : new DeviceMappingDto(deviceId, "New Echo", "", now, normalizedLocale);
        }

        return Task.CompletedTask;
    }

    public Task UpsertDeviceAsync(
        string deviceId,
        string friendlyName,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Task.CompletedTask;

        var trimmedId = deviceId.Trim();
        lock (_lock)
        {
            var hasExisting = _devices.TryGetValue(trimmedId, out var existing);
            var lastSeen = hasExisting
                ? existing!.LastSeenUtc
                : _timeProvider.GetUtcNow().UtcDateTime;
            _devices[trimmedId] = new DeviceMappingDto(
                trimmedId,
                friendlyName.Trim(),
                playerId.Trim(),
                lastSeen,
                existing?.Locale);
        }

        return Task.CompletedTask;
    }

    public Task RemoveDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Task.CompletedTask;

        lock (_lock)
            _devices.Remove(deviceId.Trim());

        return Task.CompletedTask;
    }

    public Task<DeviceMappingDto?> GetDeviceAsync(
        string? deviceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Task.FromResult<DeviceMappingDto?>(null);

        lock (_lock)
            return Task.FromResult(_devices.GetValueOrDefault(deviceId));
    }

    public Task<IReadOnlyList<DeviceMappingDto>> GetAllDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            IReadOnlyList<DeviceMappingDto> ordered = _devices.Values
                .OrderByDescending(d => d.LastSeenUtc)
                .ThenBy(d => d.DeviceId, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(ordered);
        }
    }
}
