using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Services;

public sealed class InMemoryInvocationLogStore(TimeProvider? timeProvider = null) : IInvocationLogStore
{
    private const int MaxInvocationLogs = 50;
    private readonly Lock _lock = new();
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly LinkedList<InvocationLogDto> _logs = [];

    public void AddLog(string requestType, string? intentName, string? deviceId, string result)
    {
        var entry = new InvocationLogDto(
            _timeProvider.GetUtcNow().UtcDateTime,
            requestType,
            intentName,
            deviceId,
            result);
        lock (_lock)
        {
            _logs.AddFirst(entry);
            while (_logs.Count > MaxInvocationLogs)
                _logs.RemoveLast();
        }
    }

    public IReadOnlyList<InvocationLogDto> GetLogs()
    {
        lock (_lock)
            return _logs.ToList();
    }
}
