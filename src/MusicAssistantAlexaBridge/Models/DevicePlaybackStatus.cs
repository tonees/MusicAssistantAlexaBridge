using System.Text.Json.Serialization;

namespace MusicAssistantAlexaBridge.Models;

[JsonConverter(typeof(JsonStringEnumConverter<DevicePlaybackStatus>))]
public enum DevicePlaybackStatus
{
    Starting,
    Playing,
    Paused,
    Stopped,
    Finished
}
