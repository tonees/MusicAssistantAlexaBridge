using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class SetupEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapSetupEndpoints()
        {
            app.MapGroup("/api/setup")
                .RequireAuthorization()
                .WithTags("Setup")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized))
                .MapGet("/", GetSetup);

            return app;
        }
    }

    public static Ok<SetupResponseDto> GetSetup(
        IOptions<BridgeOptions> cfg,
        IInteractionModelCatalog modelCatalog)
    {
        var endpointUrl = string.IsNullOrWhiteSpace(cfg.Value.SkillHostname)
            ? "https://alexa.example.com/alexa"
            : $"https://{cfg.Value.SkillHostname}/alexa";
        var skillConfigured = !string.IsNullOrWhiteSpace(cfg.Value.Alexa.SkillId);
        var locales = modelCatalog.GetSetupModels()
            .Select(m => new SetupLocaleModelDto(m.Locale, m.Label, m.ModelJson))
            .ToList();

        return TypedResults.Ok(new SetupResponseDto(
            EndpointUrl: endpointUrl,
            SkillConfigured: skillConfigured,
            ModelJson: locales.FirstOrDefault()?.ModelJson ?? "{}",
            Locales: locales));
    }
}
