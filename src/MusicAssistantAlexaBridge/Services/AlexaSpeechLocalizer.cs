using System.Collections.Frozen;
using System.Text.Json;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Serialization;

namespace MusicAssistantAlexaBridge.Services;

public sealed class AlexaSpeechLocalizer : IAlexaSpeechLocalizer
{
    private const string ResourcePrefix = "MusicAssistantAlexaBridge.Localization.";
    private const string ResourceSuffix = ".json";
    private const string FallbackLanguage = "en";

    private static readonly FrozenDictionary<string, AlexaLocalizationCatalog> CatalogsByLanguage =
        LoadCatalogs();

    public AlexaSpeechStrings GetSpeech(string? locale)
    {
        var language = ExtractLanguage(locale);
        return language is not null && CatalogsByLanguage.TryGetValue(language, out var catalog)
            ? catalog.Speech
            : CatalogsByLanguage[FallbackLanguage].Speech;
    }

    public AlexaIntentsResponseDto GetBuiltInIntentUtterances(string? locale)
    {
        var language = ExtractLanguage(locale);
        if (language is null || !CatalogsByLanguage.TryGetValue(language, out var catalog))
            return CatalogsByLanguage[FallbackLanguage].Intents;

        var normalizedLocale = locale!.Trim();
        return normalizedLocale.Contains('-', StringComparison.Ordinal)
            ? catalog.Intents with { Locale = normalizedLocale }
            : catalog.Intents;
    }

    private static FrozenDictionary<string, AlexaLocalizationCatalog> LoadCatalogs()
    {
        var assembly = typeof(AlexaSpeechLocalizer).Assembly;
        var catalogs = new Dictionary<string, AlexaLocalizationCatalog>(StringComparer.OrdinalIgnoreCase);

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !resourceName.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            var language = resourceName[ResourcePrefix.Length..^ResourceSuffix.Length];
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded localization resource '{resourceName}'.");

            var catalog = JsonSerializer.Deserialize(stream, BridgeJsonContext.Default.AlexaLocalizationCatalog);
            if (catalog?.Speech is null || catalog.Intents is null)
                throw new InvalidOperationException($"Invalid localization resource '{resourceName}'.");

            catalogs[language] = catalog;
        }

        if (!catalogs.ContainsKey(FallbackLanguage))
            throw new InvalidOperationException($"Required fallback localization '{FallbackLanguage}' was not found.");

        return catalogs.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static string? ExtractLanguage(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
            return null;

        var trimmed = locale.Trim();
        var dash = trimmed.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 ? trimmed[..dash] : trimmed;
    }
}
