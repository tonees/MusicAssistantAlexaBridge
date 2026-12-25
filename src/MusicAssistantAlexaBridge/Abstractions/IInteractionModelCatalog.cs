using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IInteractionModelCatalog
{
    IReadOnlyList<AlexaLocaleSetupModel> GetSetupModels();
}
