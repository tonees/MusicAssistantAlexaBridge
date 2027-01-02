using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class DashboardEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapDashboardEndpoints()
        {
            app.MapGroup("/api/dashboard")
                .RequireAuthorization()
                .WithTags("Dashboard")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized))
                .MapGet("/", GetDashboard);

            return app;
        }
    }

    public static async Task<Ok<DashboardResponseDto>> GetDashboard(
        IOptions<BridgeOptions> cfg,
        IPlaybackStateStore playbackStore,
        IInvocationLogStore logStore,
        IMusicAssistantClient maClient,
        IHomeAssistantClient haClient,
        IStreamUrlNormalizer urlNormalizer,
        CancellationToken cancellationToken)
    {
        var maConfigured = maClient.IsConfigured;
        var maReachable = maConfigured && await maClient.CheckConnectionAsync(cancellationToken);
        var latest = playbackStore.LatestStream;
        var streamHost = latest is not null &&
            Uri.TryCreate(latest.StreamUrl, UriKind.Absolute, out var streamUri)
                ? streamUri.Host
                : null;
        var skillEndpoint = string.IsNullOrWhiteSpace(cfg.Value.SkillHostname)
            ? null
            : $"https://{cfg.Value.SkillHostname}/alexa";
        var logs = logStore.GetLogs();

        return TypedResults.Ok(new DashboardResponseDto(
            SignatureVerified: cfg.Value.Alexa.VerifySignature,
            RefreshIntervalSeconds: cfg.Value.Dashboard.RefreshIntervalSeconds,
            Skill: new DashboardSkillSummaryDto(
                Configured: !string.IsNullOrWhiteSpace(cfg.Value.Alexa.SkillId),
                Endpoint: skillEndpoint),
            Stream: latest is null
                ? null
                : new DashboardStreamSummaryDto(
                    latest.Title,
                    latest.Artist,
                    latest.Album,
                    urlNormalizer.ResolveUiImageUrl(latest.ImageUrl ?? latest.LocalImageUrl),
                    Host: streamHost,
                    StreamUrl: latest.StreamUrl,
                    latest.UpdatedAtUtc),
            MusicAssistantApi: new DashboardMusicAssistantStatusDto(
                Configured: maConfigured,
                Reachable: maReachable,
                StreamHostnameConfigured: !string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.StreamHostname)),
            HomeAssistant: new DashboardHomeAssistantStatusDto(
                Configured: haClient.IsConfigured),
            Invocations: logs.Select(log => new DashboardInvocationDto(
                log.TimestampUtc,
                log.RequestType,
                log.IntentName,
                log.Result)).ToList()));
    }
}
