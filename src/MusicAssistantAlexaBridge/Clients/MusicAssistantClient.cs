using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Serialization;

namespace MusicAssistantAlexaBridge.Clients;

public sealed partial class MusicAssistantClient(
    HttpClient httpClient,
    IOptions<BridgeOptions> cfg,
    ILogger<MusicAssistantClient> logger) : IMusicAssistantClient
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.ApiUrl);
    public async Task<bool> SendPlayerCommandAsync(
        string playerId,
        string command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.ApiUrl) || string.IsNullOrWhiteSpace(playerId))
            return false;

        using var req = new HttpRequestMessage(HttpMethod.Post, "api");
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        var body = new MusicAssistantCommandRequestDto(
            Command: $"players/cmd/{command}",
            Args: new MusicAssistantCommandArgsDto(playerId));
        req.Content = JsonContent.Create(body, BridgeJsonContext.Default.MusicAssistantCommandRequestDto);

        try
        {
            using var res = await httpClient.SendAsync(req, cancellationToken);
            return res.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex)
        {
            LogSendCommandFailed(logger, ex);
            return false;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSendCommandTimedOut(logger, ex);
            return false;
        }
    }

    public async Task<MusicAssistantQueueProbeResult> GetActiveQueueAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(playerId))
            return new(false, null, false);

        using var req = new HttpRequestMessage(HttpMethod.Post, "api");
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        var body = new MusicAssistantCommandRequestDto(
            Command: "player_queues/get_active_queue",
            Args: new MusicAssistantCommandArgsDto(playerId));
        req.Content = JsonContent.Create(body, BridgeJsonContext.Default.MusicAssistantCommandRequestDto);

        try
        {
            using var res = await httpClient.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode)
                return new(false, null, false);

            await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            var queueElement = root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("result", out var resultElement)
                    ? resultElement
                    : root;

            if (queueElement.ValueKind == JsonValueKind.Null)
                return new(true, null, false);

            if (queueElement.ValueKind != JsonValueKind.Object)
                return new(false, null, false);

            var queueId = ReadStringProperty(queueElement, "queue_id") ?? playerId;
            var hasCurrentItem = queueElement.TryGetProperty("current_item", out var currentItem) &&
                currentItem.ValueKind == JsonValueKind.Object;
            var hasQueuedItems = queueElement.TryGetProperty("items", out var itemsProp) &&
                ((itemsProp.ValueKind == JsonValueKind.Number && itemsProp.TryGetInt32(out var count) && count > 0) ||
                 (itemsProp.ValueKind == JsonValueKind.Array && itemsProp.GetArrayLength() > 0));

            return new(true, queueId, hasCurrentItem || hasQueuedItems);
        }
        catch (HttpRequestException ex)
        {
            LogSendCommandFailed(logger, ex);
            return new(false, null, false);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSendCommandTimedOut(logger, ex);
            return new(false, null, false);
        }
        catch (JsonException ex)
        {
            LogSendCommandFailed(logger, ex);
            return new(false, null, false);
        }
    }

    public async Task<bool> ResumeQueueAsync(
        string queueId,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(queueId))
            return false;

        using var req = new HttpRequestMessage(HttpMethod.Post, "api");
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        var body = new MusicAssistantQueueCommandRequestDto(
            Command: "player_queues/resume",
            Args: new MusicAssistantQueueCommandArgsDto(queueId));
        req.Content = JsonContent.Create(body, BridgeJsonContext.Default.MusicAssistantQueueCommandRequestDto);

        try
        {
            using var res = await httpClient.SendAsync(req, cancellationToken);
            return res.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex)
        {
            LogSendCommandFailed(logger, ex);
            return false;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSendCommandTimedOut(logger, ex);
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public async Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.ApiUrl)) return false;
        try
        {
            using var res = await httpClient.GetAsync("", cancellationToken);
            return (int)res.StatusCode < 500;
        }
        catch (HttpRequestException ex)
        {
            LogConnectionCheckFailed(logger, ex);
            return false;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogConnectionCheckTimedOut(logger, ex);
            return false;
        }
    }

    public async Task<IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>?> GetPlayersAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return null;

        using var req = new HttpRequestMessage(HttpMethod.Post, "api");
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        req.Content = JsonContent.Create(
            new MusicAssistantSimpleCommandRequestDto("players/all"),
            BridgeJsonContext.Default.MusicAssistantSimpleCommandRequestDto);

        try
        {
            using var res = await httpClient.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode)
                return null;

            await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var playersElement = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement
                : doc.RootElement.ValueKind == JsonValueKind.Object &&
                  doc.RootElement.TryGetProperty("result", out var resultElement) &&
                  resultElement.ValueKind == JsonValueKind.Array
                    ? resultElement
                    : default;

            if (playersElement.ValueKind != JsonValueKind.Array)
                return null;

            var players = new Dictionary<string, MusicAssistantPlayerStateDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in playersElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                var id = ReadStringProperty(item, "player_id");
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                var name = ReadStringProperty(item, "name") ?? ReadStringProperty(item, "display_name");
                string? title = null;
                string? artist = null;
                string? album = null;
                string? imageUrl = null;

                if (item.TryGetProperty("current_media", out var media) &&
                    media.ValueKind == JsonValueKind.Object)
                {
                    title = ReadStringProperty(media, "title");
                    artist = ReadStringProperty(media, "artist");
                    album = ReadStringProperty(media, "album");
                    imageUrl = ReadStringProperty(media, "image_url");
                }

                players[id] = new MusicAssistantPlayerStateDto(
                    id,
                    name,
                    title,
                    artist,
                    album,
                    imageUrl);
            }

            return players;
        }
        catch (HttpRequestException ex)
        {
            LogListPlayersFailed(logger, ex);
            return null;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogListPlayersTimedOut(logger, ex);
            return null;
        }
        catch (JsonException ex)
        {
            LogListPlayersFailed(logger, ex);
            return null;
        }
    }

    private static string? ReadStringProperty(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;

        var value = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send the Music Assistant command.")]
    private static partial void LogSendCommandFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timed out while sending the Music Assistant command.")]
    private static partial void LogSendCommandTimedOut(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to check the Music Assistant connection.")]
    private static partial void LogConnectionCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timed out while checking the Music Assistant connection.")]
    private static partial void LogConnectionCheckTimedOut(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch players from Music Assistant.")]
    private static partial void LogListPlayersFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timed out while fetching players from Music Assistant.")]
    private static partial void LogListPlayersTimedOut(ILogger logger, Exception exception);
}
