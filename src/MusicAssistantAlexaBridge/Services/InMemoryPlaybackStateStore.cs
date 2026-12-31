using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Services;

public sealed class InMemoryPlaybackStateStore(TimeProvider? timeProvider = null) : IPlaybackStateStore
{
    private static readonly TimeSpan CommandEchoWindow = TimeSpan.FromSeconds(8);
    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, DevicePlaybackDto> _devicePlaybacks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StreamPayloadDto> _playerStreams = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _pendingCommandEchoes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _playerActionTickets = new(StringComparer.OrdinalIgnoreCase);

    public StreamPayloadDto? LatestStream
    {
        get { lock (_lock) return field; }
        set { lock (_lock) field = value; }
    }

    public StreamPayloadDto? GetPlayerStream(string? playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return null;
        lock (_lock)
            return _playerStreams.GetValueOrDefault(playerId.Trim());
    }

    public string? FindPlayerIdByStreamUrl(string? streamUrl)
    {
        if (string.IsNullOrWhiteSpace(streamUrl)) return null;
        lock (_lock)
            return FindTrackedPlayerIdUnsafe(streamUrl);
    }

    public void TrackDevicePlayback(string? deviceId, StreamPayloadDto stream, string status)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (_lock)
            _devicePlaybacks[deviceId] = new DevicePlaybackDto(stream, status, UtcNow());
    }

    public DevicePlaybackDto? GetDevicePlayback(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return null;
        lock (_lock)
            return _devicePlaybacks.GetValueOrDefault(deviceId);
    }

    public void UpdateDevicePlayback(
        string? deviceId,
        string status,
        string? token = null,
        long? offsetInMilliseconds = null)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        lock (_lock)
        {
            if (!_devicePlaybacks.TryGetValue(deviceId, out var playback) ||
                (!string.IsNullOrEmpty(token) &&
                 !string.Equals(playback.Stream.Token, token, StringComparison.Ordinal)))
                return;

            var stream = offsetInMilliseconds is >= 0
                ? playback.Stream with { OffsetInMilliseconds = offsetInMilliseconds.Value }
                : playback.Stream;
            _devicePlaybacks[deviceId] = playback with
            {
                Stream = stream,
                Status = status,
                UpdatedAtUtc = UtcNow()
            };
        }
    }

    public void UpdatePlaybackOffset(string? token, long offsetInMilliseconds)
    {
        if (string.IsNullOrWhiteSpace(token) || offsetInMilliseconds < 0) return;
        lock (_lock)
        {
            if (LatestStream is { } current &&
                string.Equals(current.Token, token, StringComparison.Ordinal))
                LatestStream = current with { OffsetInMilliseconds = offsetInMilliseconds };

            foreach (var (playerId, playerStream) in _playerStreams)
            {
                if (string.Equals(playerStream.Token, token, StringComparison.Ordinal))
                {
                    _playerStreams[playerId] = playerStream with { OffsetInMilliseconds = offsetInMilliseconds };
                    break;
                }
            }
        }
    }

    public void UpdateDevicePlaybackForPlayer(
        StreamPayloadDto stream,
        IReadOnlyList<DeviceMappingDto> devices)
    {
        if (string.IsNullOrWhiteSpace(stream.PlayerId))
            return;

        var playerId = stream.PlayerId.Trim();
        lock (_lock)
            ApplyPlayerStreamUnsafe(stream, playerId, devices);
    }

    public void MarkPlayerCommandSent(string? deviceId, string command)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(command))
            return;

        var key = BuildEchoKey(deviceId, command);
        lock (_lock)
        {
            PruneExpiredEchoesUnsafe();
            _pendingCommandEchoes[key] = UtcNow() + CommandEchoWindow;
        }
    }

    public bool TryConsumePlayerCommandEcho(string? deviceId, string command)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(command))
            return false;

        var key = BuildEchoKey(deviceId, command);
        lock (_lock)
        {
            if (!_pendingCommandEchoes.Remove(key, out var expiresAtUtc))
                return false;

            return expiresAtUtc >= UtcNow();
        }
    }

    public long NextPlayerActionTicket(string? playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId))
            return 0;

        var key = playerId.Trim();
        lock (_lock)
        {
            var next = _playerActionTickets.GetValueOrDefault(key) + 1;
            _playerActionTickets[key] = next;
            return next;
        }
    }

    public bool IsCurrentPlayerActionTicket(string? playerId, long ticket)
    {
        if (string.IsNullOrWhiteSpace(playerId) || ticket <= 0)
            return false;

        lock (_lock)
            return _playerActionTickets.TryGetValue(playerId.Trim(), out var current) && current == ticket;
    }

    public void RemoveDevicePlayback(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        var trimmed = deviceId.Trim();
        var prefix = $"{trimmed}\n";
        lock (_lock)
        {
            _devicePlaybacks.Remove(trimmed);
            foreach (var key in _pendingCommandEchoes.Keys.ToList())
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    _pendingCommandEchoes.Remove(key);
            }
        }
    }

    private string? FindTrackedPlayerIdUnsafe(string streamUrl)
    {
        foreach (var (playerId, playerStream) in _playerStreams)
        {
            if (string.Equals(playerStream.StreamUrl, streamUrl, StringComparison.Ordinal))
                return playerId;
        }

        foreach (var (_, playback) in _devicePlaybacks)
        {
            if (!string.IsNullOrWhiteSpace(playback.Stream.PlayerId) &&
                string.Equals(playback.Stream.StreamUrl, streamUrl, StringComparison.Ordinal))
                return playback.Stream.PlayerId;
        }

        return null;
    }

    private void ApplyPlayerStreamUnsafe(
        StreamPayloadDto stream,
        string playerId,
        IReadOnlyList<DeviceMappingDto> devices)
    {
        var now = UtcNow();
        _playerStreams[playerId] = stream;

        foreach (var deviceId in CollectTargetDeviceIdsUnsafe(playerId, devices))
        {
            var existing = _devicePlaybacks.GetValueOrDefault(deviceId);
            var status = existing?.Status is "Playing" or "Starting" ? existing.Status : "Starting";
            var updatedStream = PreserveActiveToken(existing?.Stream, stream);
            _devicePlaybacks[deviceId] = new DevicePlaybackDto(updatedStream, status, now);
        }
    }

    private HashSet<string> CollectTargetDeviceIdsUnsafe(
        string playerId,
        IReadOnlyList<DeviceMappingDto> devices)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var device in devices)
        {
            if (string.Equals(device.PlayerId, playerId, StringComparison.OrdinalIgnoreCase))
                ids.Add(device.DeviceId);
        }

        foreach (var (deviceId, playback) in _devicePlaybacks)
        {
            if (string.Equals(playback.Stream.PlayerId, playerId, StringComparison.OrdinalIgnoreCase))
                ids.Add(deviceId);
        }

        return ids;
    }

    private static StreamPayloadDto PreserveActiveToken(
        StreamPayloadDto? existingStream,
        StreamPayloadDto incomingStream) =>
        existingStream is not null &&
        string.Equals(existingStream.StreamUrl, incomingStream.StreamUrl, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(existingStream.Token)
            ? incomingStream with { Token = existingStream.Token }
            : incomingStream;

    private static string BuildEchoKey(string deviceId, string command) =>
        $"{deviceId.Trim()}\n{command.Trim().ToLowerInvariant()}";

    private void PruneExpiredEchoesUnsafe()
    {
        if (_pendingCommandEchoes.Count == 0) return;

        var now = UtcNow();
        foreach (var (key, expiresAtUtc) in _pendingCommandEchoes.ToList())
        {
            if (expiresAtUtc < now)
                _pendingCommandEchoes.Remove(key);
        }
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;
}
