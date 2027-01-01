using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Endpoints;

public static class DevicesEndpoints
{
    extension(IEndpointRouteBuilder app)
    {
        public IEndpointRouteBuilder MapDevicesEndpoints()
        {
            var group = app.MapGroup("/api/devices")
                .RequireAuthorization()
                .WithTags("Devices")
                .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status401Unauthorized));

            group.MapGet("/", GetDevices);

            group.MapGet("/players", GetMusicAssistantPlayers);

            group.MapPut("/", UpsertDevice)
                .ProducesValidationProblem();

            group.MapDelete("/{deviceId}", DeleteDevice);

            return app;
        }
    }

    public static async Task<Ok<IReadOnlyList<DeviceResponseDto>>> GetDevices(
        IDeviceStore deviceStore,
        IPlaybackStateStore playbackStore,
        IMusicAssistantClient maClient,
        IStreamUrlNormalizer urlNormalizer,
        TimeProvider timeProvider,
        HttpResponse httpResponse,
        CancellationToken cancellationToken)
    {
        httpResponse.Headers["X-MusicAssistant-Api-Configured"] = maClient.IsConfigured ? "true" : "false";

        var devices = await deviceStore.GetAllDevicesAsync(cancellationToken);
        var playersById = await maClient.GetPlayersAsync(cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        IReadOnlyList<DeviceResponseDto> response = devices.Select(device =>
        {
            var playback = playbackStore.GetDevicePlayback(device.DeviceId);
            MusicAssistantPlayerStateDto? maPlayer = null;
            bool? playerVerified = null;
            if (playersById is not null && !string.IsNullOrWhiteSpace(device.PlayerId))
            {
                playerVerified = playersById.TryGetValue(device.PlayerId.Trim(), out maPlayer);
            }

            var summary = BuildPlaybackSummary(playback, maPlayer, urlNormalizer, nowUtc);
            return new DeviceResponseDto(
                device.DeviceId,
                device.FriendlyName,
                device.PlayerId,
                device.LastSeenUtc,
                summary,
                playerVerified);
        }).ToList();

        return TypedResults.Ok(response);
    }

    private static DevicePlaybackSummaryDto? BuildPlaybackSummary(
        DevicePlaybackDto? localPlayback,
        MusicAssistantPlayerStateDto? maPlayer,
        IStreamUrlNormalizer urlNormalizer,
        DateTime nowUtc)
    {
        if (localPlayback is null)
            return null;

        var enrichWithLiveMedia = localPlayback.Status is DevicePlaybackStatus.Playing or DevicePlaybackStatus.Starting &&
            maPlayer is not null &&
            (!string.IsNullOrWhiteSpace(maPlayer.Title) ||
             !string.IsNullOrWhiteSpace(maPlayer.Artist) ||
             !string.IsNullOrWhiteSpace(maPlayer.Album));

        var liveImageUrl = enrichWithLiveMedia
            ? urlNormalizer.ResolveUiImageUrl(maPlayer!.ImageUrl)
            : null;
        var fallbackImageUrl = urlNormalizer.ResolveUiImageUrl(
            localPlayback.Stream.ImageUrl ?? localPlayback.Stream.LocalImageUrl);

        return new DevicePlaybackSummaryDto(
            Status: localPlayback.Status,
            UpdatedAtUtc: enrichWithLiveMedia ? nowUtc : localPlayback.UpdatedAtUtc,
            Title: enrichWithLiveMedia ? maPlayer!.Title : localPlayback.Stream.Title,
            Artist: enrichWithLiveMedia ? maPlayer!.Artist : localPlayback.Stream.Artist,
            Album: enrichWithLiveMedia ? maPlayer!.Album : localPlayback.Stream.Album,
            ImageUrl: liveImageUrl ?? fallbackImageUrl,
            StreamUrl: localPlayback.Stream.StreamUrl);
    }

    public static async Task<Ok<IReadOnlyList<MusicAssistantPlayerOptionDto>>> GetMusicAssistantPlayers(
        IMusicAssistantClient maClient,
        CancellationToken cancellationToken)
    {
        var playersById = await maClient.GetPlayersAsync(cancellationToken);
        IReadOnlyList<MusicAssistantPlayerOptionDto> options = playersById is null
            ? []
            : playersById.Values
                .Select(player => new MusicAssistantPlayerOptionDto(
                    player.PlayerId,
                    string.IsNullOrWhiteSpace(player.Name) ? player.PlayerId : player.Name))
                .OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(option => option.PlayerId, StringComparer.OrdinalIgnoreCase)
                .ToList();

        return TypedResults.Ok(options);
    }

    public static async Task<NoContent> UpsertDevice(
        [FromBody] UpsertDeviceRequestDto payload,
        IDeviceStore deviceStore,
        CancellationToken cancellationToken)
    {
        await deviceStore.UpsertDeviceAsync(
            payload.DeviceId,
            payload.FriendlyName ?? "",
            payload.PlayerId ?? "",
            cancellationToken);
        return TypedResults.NoContent();
    }

    public static async Task<NoContent> DeleteDevice(
        string deviceId,
        IDeviceStore deviceStore,
        IPlaybackStateStore playbackStore,
        CancellationToken cancellationToken)
    {
        await deviceStore.RemoveDeviceAsync(deviceId, cancellationToken);
        playbackStore.RemoveDevicePlayback(deviceId);
        return TypedResults.NoContent();
    }
}
