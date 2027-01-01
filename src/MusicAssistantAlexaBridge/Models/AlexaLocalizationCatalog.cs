using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Models;

internal sealed record AlexaLocalizationCatalog(
    AlexaSpeechStrings Speech,
    AlexaIntentsResponseDto Intents);
