using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Services;

public sealed class FileInteractionModelCatalog(string modelsDirectory) : IInteractionModelCatalog
{
    [ActivatorUtilitiesConstructor]
    public FileInteractionModelCatalog(IWebHostEnvironment environment)
        : this(ResolveModelsDirectory(environment.ContentRootPath))
    {
    }

    public IReadOnlyList<AlexaLocaleSetupModel> GetSetupModels()
    {
        if (!Directory.Exists(modelsDirectory))
            return [];

        return Directory.EnumerateFiles(modelsDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .Select(LoadModelFile)
            .OrderByDescending(m => string.Equals(m.Locale, "en-US", StringComparison.OrdinalIgnoreCase))
            .ThenBy(m => m.Locale, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static AlexaLocaleSetupModel LoadModelFile(string filePath)
    {
        var locale = Path.GetFileNameWithoutExtension(filePath);
        var json = File.ReadAllText(filePath).Trim();
        return new AlexaLocaleSetupModel(locale, locale, json);
    }

    private static string ResolveModelsDirectory(string contentRootPath)
    {
        var fromContentRoot = Path.Combine(contentRootPath, "InteractionModels");
        return Directory.Exists(fromContentRoot)
            ? fromContentRoot
            : Path.Combine(AppContext.BaseDirectory, "InteractionModels");
    }
}
