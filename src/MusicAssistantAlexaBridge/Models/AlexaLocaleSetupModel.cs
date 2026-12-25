namespace MusicAssistantAlexaBridge.Models;

public sealed record AlexaLocaleSetupModel(
    string Locale,
    string Label,
    string ModelJson);
