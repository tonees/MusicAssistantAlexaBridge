using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Services;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class DiagnosticsEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapDiagnosticsEndpoints()
        {
            app.MapGroup("/api/diagnostics")
                .RequireAuthorization()
                .WithTags("Diagnostics")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized))
                .MapGet("/", GetDiagnostics);

            return app;
        }
    }

    public static async Task<Ok<DiagnosticsResponseDto>> GetDiagnostics(
        IOptions<BridgeOptions> cfg,
        IDeviceStore deviceStore,
        IPlaybackStateStore playbackStore,
        IInvocationLogStore logStore,
        IMusicAssistantClient maClient,
        IHomeAssistantClient haClient,
        TimeProvider timeProvider,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.CacheControl = "no-store";

        var options = cfg.Value;
        var maConfigured = maClient.IsConfigured;
        var maReachable = maConfigured && await maClient.CheckConnectionAsync(cancellationToken);
        var devices = await deviceStore.GetAllDevicesAsync(cancellationToken);
        var playersById = maConfigured ? await maClient.GetPlayersAsync(cancellationToken) : null;

        var linkedCount = 0;
        var deviceItems = new List<DiagnosticsDeviceDto>(devices.Count);
        for (var i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            var linked = !string.IsNullOrWhiteSpace(device.PlayerId);
            if (linked)
                linkedCount++;

            bool? playerVerified = playersById is not null && linked
                ? playersById.ContainsKey(device.PlayerId.Trim())
                : null;

            var playback = playbackStore.GetDevicePlayback(device.DeviceId);
            var hasArtwork = playback is not null &&
                (!string.IsNullOrWhiteSpace(playback.Stream.ImageUrl) ||
                 !string.IsNullOrWhiteSpace(playback.Stream.LocalImageUrl));

            deviceItems.Add(new DiagnosticsDeviceDto(
                Index: i + 1,
                Linked: linked,
                PlayerVerified: playerVerified,
                Locale: device.Locale,
                LastSeenUtc: device.LastSeenUtc,
                PlaybackStatus: playback?.Status,
                HasArtwork: hasArtwork));
        }

        var latest = playbackStore.LatestStream;
        var logs = logStore.GetLogs();

        return TypedResults.Ok(new DiagnosticsResponseDto(
            GeneratedAtUtc: timeProvider.GetUtcNow().UtcDateTime,
            Version: BridgeVersion.Current,
            Runtime: RuntimeInformation.FrameworkDescription,
            Os: RuntimeInformation.OSDescription,
            Configuration: new DiagnosticsConfigurationDto(
                SkillIdConfigured: !string.IsNullOrWhiteSpace(options.Alexa.SkillId),
                SkillHostnameConfigured: !string.IsNullOrWhiteSpace(options.SkillHostname),
                StreamHostnameConfigured: !string.IsNullOrWhiteSpace(options.MusicAssistant.StreamHostname),
                VerifySignature: options.Alexa.VerifySignature,
                MusicAssistantApiConfigured: maConfigured,
                MusicAssistantApiReachable: maReachable,
                MusicAssistantTokenConfigured: !string.IsNullOrWhiteSpace(options.MusicAssistant.Token),
                HomeAssistantConfigured: haClient.IsConfigured,
                TrustIngress: options.HomeAssistant.TrustIngress,
                RefreshIntervalSeconds: options.Dashboard.RefreshIntervalSeconds),
            LatestStream: latest is null
                ? new DiagnosticsStreamDto(
                    Present: false,
                    PathKind: null,
                    UpdatedAtUtc: null,
                    HasTitle: false,
                    HasArtist: false,
                    HasAlbum: false,
                    HasPublicArtwork: false,
                    HasLocalArtwork: false)
                : new DiagnosticsStreamDto(
                    Present: true,
                    PathKind: StreamUrlNormalizer.ClassifyStreamPath(latest.StreamUrl),
                    UpdatedAtUtc: latest.UpdatedAtUtc,
                    HasTitle: !string.IsNullOrWhiteSpace(latest.Title),
                    HasArtist: !string.IsNullOrWhiteSpace(latest.Artist),
                    HasAlbum: !string.IsNullOrWhiteSpace(latest.Album),
                    HasPublicArtwork: !string.IsNullOrWhiteSpace(latest.ImageUrl),
                    HasLocalArtwork: !string.IsNullOrWhiteSpace(latest.LocalImageUrl)),
            Devices: new DiagnosticsDevicesSummaryDto(
                Total: devices.Count,
                Linked: linkedCount,
                Unlinked: devices.Count - linkedCount,
                Items: deviceItems),
            RecentInvocations: logs.Select(log => new DashboardInvocationDto(
                log.TimestampUtc,
                log.RequestType,
                log.IntentName,
                log.Result)).ToList()));
    }
}
