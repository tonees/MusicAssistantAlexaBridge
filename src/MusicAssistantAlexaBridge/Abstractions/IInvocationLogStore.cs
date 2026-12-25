using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IInvocationLogStore
{
    void AddLog(string requestType, string? intentName, string? deviceId, string result);
    IReadOnlyList<InvocationLogDto> GetLogs();
}
