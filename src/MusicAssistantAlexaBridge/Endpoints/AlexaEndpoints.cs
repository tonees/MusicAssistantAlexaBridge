using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class AlexaEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapAlexaEndpoints()
        {
            app.MapPost("/alexa", (
                    HttpRequest request,
                    IAlexaHandler handler,
                    CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
                .AllowAnonymous()
                .WithTags("Alexa")
                .Produces<AlexaSkillResponseDto>(StatusCodes.Status200OK)
                .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status413PayloadTooLarge)
                .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

            var group = app.MapGroup("/alexa")
                .RequireAuthorization()
                .WithTags("Alexa")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized));

            group.MapGet("/latest-url", GetLatestUrl)
                .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

            group.MapGet("/intents", GetIntents);

            group.MapPost("/intents", PostIntent)
                .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
                .Produces<ProblemDetails>(StatusCodes.Status502BadGateway)
                .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

            return app;
        }
    }

    public static Results<Ok<StreamPayloadDto>, ProblemHttpResult> GetLatestUrl(
        IPlaybackStateStore playbackStore) =>
        playbackStore.LatestStream is null
            ? TypedResults.Problem("No stream", statusCode: StatusCodes.Status404NotFound)
            : TypedResults.Ok(playbackStore.LatestStream);

    public static async Task<Ok<AlexaIntentsResponseDto>> GetIntents(
        string? locale,
        IDeviceStore deviceStore,
        IAlexaSpeechLocalizer speechLocalizer,
        CancellationToken cancellationToken)
    {
        var effectiveLocale = locale;
        if (string.IsNullOrWhiteSpace(effectiveLocale))
        {
            var devices = await deviceStore.GetAllDevicesAsync(cancellationToken);
            effectiveLocale = devices
                .Select(device => device.Locale)
                .FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate));
        }

        return TypedResults.Ok(speechLocalizer.GetBuiltInIntentUtterances(effectiveLocale));
    }

    public static async Task<Results<Ok<StatusResponseDto>, ProblemHttpResult>> PostIntent(
        [FromBody] AlexaIntentCommandDto payload,
        IHomeAssistantClient haClient,
        CancellationToken cancellationToken)
    {
        if (!haClient.IsConfigured)
            return TypedResults.Problem(
                "Bridge:HomeAssistant:ApiUrl and Bridge:HomeAssistant:Token are not configured.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        if (!haClient.TryGetService(payload.Command, out var service))
            return TypedResults.Problem("Unsupported command.", statusCode: StatusCodes.Status400BadRequest);

        if (string.IsNullOrWhiteSpace(payload.PlayerId) ||
            !payload.PlayerId.StartsWith("media_player.", StringComparison.Ordinal))
            return TypedResults.Problem(
                "player_id must be a Home Assistant media_player entity_id.",
                statusCode: StatusCodes.Status400BadRequest);

        if (service == "volume_set" && payload.VolumeLevel is null)
            return TypedResults.Problem(
                "volume_level must be between 0 and 1 for the volume_set command.",
                statusCode: StatusCodes.Status400BadRequest);

        var result = await haClient.SendPlayerCommandAsync(
            service,
            payload.PlayerId,
            payload.VolumeLevel,
            cancellationToken);

        return result.IsSuccess
            ? TypedResults.Ok(new StatusResponseDto("ok"))
            : TypedResults.Problem(
                result.StatusCode is null
                    ? "Unable to reach Home Assistant."
                    : $"Home Assistant returned HTTP {result.StatusCode}.",
                statusCode: StatusCodes.Status502BadGateway);
    }
}
