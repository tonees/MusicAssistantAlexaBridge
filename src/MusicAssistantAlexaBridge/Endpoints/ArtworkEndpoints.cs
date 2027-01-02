using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class ArtworkEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapArtworkEndpoints()
        {
            app.MapGroup("/api/artwork")
                .RequireAuthorization()
                .WithTags("Artwork")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized))
                .MapGet("/", GetArtwork)
                .Produces(StatusCodes.Status200OK)
                .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
                .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
                .Produces<ProblemDetails>(StatusCodes.Status502BadGateway)
                .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

            return app;
        }
    }

    public static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetArtwork(
        string? path,
        IMusicAssistantClient maClient,
        IStreamUrlNormalizer urlNormalizer,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (!maClient.IsConfigured)
            return TypedResults.Problem(
                "Music Assistant API is not configured.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        if (!urlNormalizer.TryResolveMusicAssistantArtworkUri(path, out var artworkUri))
            return TypedResults.Problem(
                "Invalid artwork path.",
                statusCode: StatusCodes.Status400BadRequest);

        var result = await maClient.GetArtworkAsync(artworkUri, cancellationToken);
        if (result.Status == ArtworkFetchStatus.Ok)
        {
            response.Headers.CacheControl = "private, max-age=300";
            response.Headers.XContentTypeOptions = "nosniff";
            return TypedResults.File(result.Content!, result.ContentType!);
        }

        return result.Status switch
        {
            ArtworkFetchStatus.NotConfigured => TypedResults.Problem(
                "Music Assistant API is not configured.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            ArtworkFetchStatus.NotFound => TypedResults.Problem(
                "Artwork not found.",
                statusCode: StatusCodes.Status404NotFound),
            _ => TypedResults.Problem(
                "Failed to fetch artwork from Music Assistant.",
                statusCode: StatusCodes.Status502BadGateway)
        };
    }
}
