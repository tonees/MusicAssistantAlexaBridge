using System.Collections.Frozen;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Serialization;

namespace MusicAssistantAlexaBridge.Clients;

public sealed partial class HomeAssistantClient(
    HttpClient httpClient,
    IOptions<BridgeOptions> cfg,
    ILogger<HomeAssistantClient> logger) : IHomeAssistantClient
{
    private static readonly FrozenDictionary<string, string> ServiceByCommand =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["play"] = "media_play",
            ["pause"] = "media_pause",
            ["stop"] = "media_stop",
            ["next"] = "media_next_track",
            ["previous"] = "media_previous_track",
            ["volume_set"] = "volume_set",
            ["set_volume"] = "volume_set",
            ["volume_up"] = "volume_up",
            ["volume_down"] = "volume_down",
            ["volume_mute"] = "volume_mute",
            ["volume_unmute"] = "volume_unmute"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(cfg.Value.HomeAssistant.ApiUrl) &&
        !string.IsNullOrWhiteSpace(cfg.Value.HomeAssistant.Token);

    public bool TryGetService(string? command, out string service)
    {
        if (!string.IsNullOrWhiteSpace(command) &&
            ServiceByCommand.TryGetValue(command.Trim(), out service!))
            return true;

        service = "";
        return false;
    }

    public async Task<HomeAssistantCommandResult> SendPlayerCommandAsync(
        string service,
        string playerId,
        double? volumeLevel = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) return HomeAssistantCommandResult.Unreachable;

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/services/media_player/{service}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.HomeAssistant.Token);

        var body = new HomeAssistantServiceRequestDto(
            EntityId: playerId,
            VolumeLevel: service == "volume_set" ? volumeLevel : null);
        request.Content = JsonContent.Create(body, BridgeJsonContext.Default.HomeAssistantServiceRequestDto);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var statusCode = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
                return HomeAssistantCommandResult.Success(statusCode);

            LogHomeAssistantRejected(logger, service, statusCode);
            return HomeAssistantCommandResult.HttpError(statusCode);
        }
        catch (HttpRequestException ex)
        {
            LogSendCommandFailed(logger, ex);
            return HomeAssistantCommandResult.Unreachable;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSendCommandTimedOut(logger, ex);
            return HomeAssistantCommandResult.Unreachable;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Home Assistant rejected the {Service} command: HTTP {StatusCode}.")]
    private static partial void LogHomeAssistantRejected(ILogger logger, string service, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send the Home Assistant command.")]
    private static partial void LogSendCommandFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timed out while sending the Home Assistant command.")]
    private static partial void LogSendCommandTimedOut(ILogger logger, Exception exception);
}
