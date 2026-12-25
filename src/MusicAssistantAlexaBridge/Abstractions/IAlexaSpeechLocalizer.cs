using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IAlexaSpeechLocalizer
{
    AlexaSpeechStrings GetSpeech(string? locale);
}
