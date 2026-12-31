using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IPlaybackStateStore
{
    StreamPayloadDto? LatestStream { get; set; }
    StreamPayloadDto? GetPlayerStream(string? playerId);
    string? FindPlayerIdByStreamUrl(string? streamUrl);
    void TrackDevicePlayback(string? deviceId, StreamPayloadDto stream, DevicePlaybackStatus status);
    DevicePlaybackDto? GetDevicePlayback(string? deviceId);
    void UpdateDevicePlayback(string? deviceId, DevicePlaybackStatus status, string? token = null, long? offsetInMilliseconds = null);
    void UpdatePlaybackOffset(string? token, long offsetInMilliseconds);
    void UpdateDevicePlaybackForPlayer(StreamPayloadDto stream, IReadOnlyList<DeviceMappingDto> devices);
    void MarkPlayerCommandSent(string? deviceId, PlayerCommandEchoKey echoKey);
    bool TryConsumePlayerCommandEcho(string? deviceId, PlayerCommandEchoKey echoKey);
    long NextPlayerActionTicket(string? playerId);
    bool IsCurrentPlayerActionTicket(string? playerId, long ticket);
    void RecordPlayerPush(string? playerId);
    string? TryGetUnambiguousRecentPushPlayerId(IReadOnlySet<string> assignedPlayerIds);
    void RemoveDevicePlayback(string? deviceId);
}
