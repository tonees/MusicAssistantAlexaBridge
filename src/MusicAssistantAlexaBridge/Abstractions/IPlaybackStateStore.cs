using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IPlaybackStateStore
{
    StreamPayloadDto? LatestStream { get; set; }
    StreamPayloadDto? GetPlayerStream(string? playerId);
    string? FindPlayerIdByStreamUrl(string? streamUrl);
    void TrackDevicePlayback(string? deviceId, StreamPayloadDto stream, string status);
    DevicePlaybackDto? GetDevicePlayback(string? deviceId);
    void UpdateDevicePlayback(string? deviceId, string status, string? token = null, long? offsetInMilliseconds = null);
    void UpdatePlaybackOffset(string? token, long offsetInMilliseconds);
    void UpdateDevicePlaybackForPlayer(StreamPayloadDto stream, IReadOnlyList<DeviceMappingDto> devices);
    void RemoveDevicePlayback(string? deviceId);
}
