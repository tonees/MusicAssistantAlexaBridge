using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Endpoints;

public static partial class MusicAssistantEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapMusicAssistantEndpoints()
        {
            var group = app.MapGroup("/ma")
                .RequireAuthorization()
                .WithTags("MusicAssistant")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized));

            group.MapPost("/push-url", PushUrl)
                .AddEndpointFilter(static (context, next) =>
                {
                    context.HttpContext.Response.Headers.Connection = "close";
                    return next(context);
                })
                .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

            group.MapGet("/latest-url", GetLatestUrl)
                .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

            return app;
        }
    }

    public static async Task<Results<Ok<PushUrlResponseDto>, ProblemHttpResult>> PushUrl(
        [FromBody] StreamPayloadDto payload,
        IDeviceStore deviceStore,
        IPlaybackStateStore playbackStore,
        IStreamUrlNormalizer urlNormalizer,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var streamUrl = urlNormalizer.RewriteStreamUrl(payload.StreamUrl);
        if (streamUrl is null)
        {
            LogInvalidStreamUrl(loggerFactory.CreateLogger("MusicAssistantEndpoints"));
            return TypedResults.Problem(
                "streamUrl must be a valid HTTPS URL accessible to Alexa.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var imageUrl = payload.ImageUrl;
        string? localImageUrl = null;
        var invalidImageUrl = !urlNormalizer.IsValidImageUrl(imageUrl);
        if (invalidImageUrl)
        {
            var logger = loggerFactory.CreateLogger("MusicAssistantEndpoints");
            LogInvalidImageUrl(logger);
            localImageUrl = urlNormalizer.ExtractMusicAssistantArtworkPath(imageUrl);
            imageUrl = null;
        }

        var resolvedPlayerId = string.IsNullOrWhiteSpace(payload.PlayerId)
            ? playbackStore.FindPlayerIdByStreamUrl(streamUrl)
            : payload.PlayerId;

        var normalized = payload with
        {
            StreamUrl = streamUrl,
            ImageUrl = imageUrl,
            LocalImageUrl = localImageUrl,
            PlayerId = resolvedPlayerId,
            UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            Token = Guid.NewGuid().ToString("N"),
            OffsetInMilliseconds = 0
        };
        playbackStore.LatestStream = normalized;
        if (!string.IsNullOrWhiteSpace(payload.PlayerId))
            playbackStore.RecordPlayerPush(normalized.PlayerId);

        if (!string.IsNullOrWhiteSpace(normalized.PlayerId))
        {
            var devices = await deviceStore.GetAllDevicesAsync(cancellationToken);
            playbackStore.UpdateDevicePlaybackForPlayer(normalized, devices);
        }

        return TypedResults.Ok(new PushUrlResponseDto(
            Status: "ok",
            StreamUrl: normalized.StreamUrl,
            Warning: invalidImageUrl
                ? "imageUrl was ignored; the stream was saved without artwork."
                : null));
    }

    public static Results<Ok<StreamPayloadDto>, ProblemHttpResult> GetLatestUrl(
        IPlaybackStateStore playbackStore) =>
        playbackStore.LatestStream is null
            ? TypedResults.Problem("No stream pushed yet", statusCode: StatusCodes.Status404NotFound)
            : TypedResults.Ok(playbackStore.LatestStream);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Rejected streamUrl in /ma/push-url: URL must be HTTPS, or set stream_hostname (Bridge:MusicAssistant:StreamHostname) to rewrite local HTTP stream URLs.")]
    private static partial void LogInvalidStreamUrl(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring non-HTTPS imageUrl; playback will continue without artwork.")]
    private static partial void LogInvalidImageUrl(ILogger logger);
}
