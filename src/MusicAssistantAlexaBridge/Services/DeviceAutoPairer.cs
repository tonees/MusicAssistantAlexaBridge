using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Services;

public sealed class DeviceAutoPairer(
    IDeviceStore deviceStore,
    IPlaybackStateStore playbackStore,
    IInvocationLogStore logStore,
    IMusicAssistantClient maClient,
    TimeProvider? timeProvider = null) : IDeviceAutoPairer
{
    private const string DefaultDeviceFriendlyName = "New Echo";
    private static readonly TimeSpan AutoRenameLookupTimeout = TimeSpan.FromMilliseconds(1500);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<string?> ResolveOrAutoPairPlayerIdAsync(
        string? deviceId,
        DeviceMappingDto? device,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(device?.PlayerId))
            return device.PlayerId;

        if (string.IsNullOrWhiteSpace(deviceId))
            return null;

        var devices = await deviceStore.GetAllDevicesAsync(cancellationToken);
        var currentEntry = devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(currentEntry?.PlayerId))
            return currentEntry.PlayerId;

        var assignedPlayerIds = devices
            .Where(d => !string.IsNullOrWhiteSpace(d.PlayerId))
            .Select(d => d.PlayerId.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidatePlayerId = playbackStore.TryGetUnambiguousRecentPushPlayerId(assignedPlayerIds);
        if (string.IsNullOrWhiteSpace(candidatePlayerId))
            return null;

        var currentName = currentEntry?.FriendlyName ?? device?.FriendlyName;
        var isDefaultName = string.IsNullOrWhiteSpace(currentName) ||
            string.Equals(currentName, DefaultDeviceFriendlyName, StringComparison.OrdinalIgnoreCase);
        var friendlyName = string.IsNullOrWhiteSpace(currentName) ? DefaultDeviceFriendlyName : currentName;

        if (isDefaultName && maClient.IsConfigured)
            friendlyName = await LookupPlayerFriendlyNameAsync(candidatePlayerId, friendlyName, cancellationToken);

        await deviceStore.UpsertDeviceAsync(deviceId, friendlyName, candidatePlayerId, cancellationToken);
        logStore.AddLog("AutoPair", null, deviceId, $"Linked to {candidatePlayerId} ({friendlyName})");
        return candidatePlayerId;
    }

    private async Task<string> LookupPlayerFriendlyNameAsync(
        string playerId,
        string fallbackName,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(AutoRenameLookupTimeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var players = await maClient.GetPlayersAsync(linkedCts.Token);
            return players is not null &&
                players.TryGetValue(playerId, out var player) &&
                !string.IsNullOrWhiteSpace(player.Name)
                    ? player.Name.Trim()
                    : fallbackName;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return fallbackName;
        }
    }
}
