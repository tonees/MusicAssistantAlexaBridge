using System.Collections.Frozen;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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
    private const int MaxArtworkBytes = 5 * 1024 * 1024;
    private const int ArtworkReadBufferSize = 16 * 1024;

    private static readonly FrozenSet<string> AllowedArtworkContentTypes =
        new[]
        {
            "image/jpeg",
            "image/png",
            "image/webp",
            "image/gif",
            "image/avif"
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.ApiUrl);

    public Task<bool> SendPlayerCommandAsync(
        string playerId,
        MusicAssistantPlayerCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(playerId))
            return Task.FromResult(false);

        var commandName = command switch
        {
            MusicAssistantPlayerCommand.Pause => "pause",
            MusicAssistantPlayerCommand.Stop => "stop",
            MusicAssistantPlayerCommand.Next => "next",
            MusicAssistantPlayerCommand.Previous => "previous",
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unsupported Music Assistant player command.")
        };

        var body = new MusicAssistantCommandRequestDto(
            Command: $"players/cmd/{commandName}",
            Args: new MusicAssistantCommandArgsDto(playerId));
        return PostCommandAsync(body, BridgeJsonContext.Default.MusicAssistantCommandRequestDto, cancellationToken);
    }

    public async Task<MusicAssistantQueueProbeResult> GetActiveQueueAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(playerId))
            return new(MusicAssistantQueueProbeStatus.Unreachable);

        var body = new MusicAssistantCommandRequestDto(
            Command: "player_queues/get_active_queue",
            Args: new MusicAssistantCommandArgsDto(playerId));
        using var req = CreateApiRequest(body, BridgeJsonContext.Default.MusicAssistantCommandRequestDto);

        try
        {
            using var res = await httpClient.SendAsync(req, cancellationToken);
            if (!res.IsSuccessStatusCode)
                return new(MusicAssistantQueueProbeStatus.Unreachable);

            await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            var queueElement = root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("result", out var resultElement)
                    ? resultElement
                    : root;

            return queueElement.ValueKind switch
            {
                JsonValueKind.Null => new(MusicAssistantQueueProbeStatus.Empty),
                JsonValueKind.Object => ParseActiveQueue(queueElement, playerId),
                _ => new(MusicAssistantQueueProbeStatus.Unreachable)
            };
        }
        catch (HttpRequestException ex)
        {
            LogSendCommandFailed(logger, ex);
            return new(MusicAssistantQueueProbeStatus.Unreachable);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogSendCommandTimedOut(logger, ex);
            return new(MusicAssistantQueueProbeStatus.Unreachable);
        }
        catch (JsonException ex)
        {
            LogSendCommandFailed(logger, ex);
            return new(MusicAssistantQueueProbeStatus.Unreachable);
        }
    }

    public Task<bool> ResumeQueueAsync(
        string queueId,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(queueId))
            return Task.FromResult(false);

        var body = new MusicAssistantQueueCommandRequestDto(
            Command: "player_queues/resume",
            Args: new MusicAssistantQueueCommandArgsDto(queueId));
        return PostCommandAsync(body, BridgeJsonContext.Default.MusicAssistantQueueCommandRequestDto, cancellationToken);
    }

    public Task<bool> PlayQueueIndexAsync(
        string queueId,
        int index,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(queueId) || index < 0)
            return Task.FromResult(false);

        var body = new MusicAssistantPlayIndexRequestDto(
            Command: "player_queues/play_index",
            Args: new MusicAssistantPlayIndexArgsDto(queueId, index));
        return PostCommandAsync(body, BridgeJsonContext.Default.MusicAssistantPlayIndexRequestDto, cancellationToken);
    }

    public Task<bool> SetQueueRepeatAsync(
        string queueId,
        MusicAssistantRepeatMode repeatMode,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(queueId))
            return Task.FromResult(false);

        var mode = repeatMode switch
        {
            MusicAssistantRepeatMode.Off => "off",
            MusicAssistantRepeatMode.One => "one",
            MusicAssistantRepeatMode.All => "all",
            _ => throw new ArgumentOutOfRangeException(nameof(repeatMode), repeatMode, "Unsupported Music Assistant repeat mode.")
        };

        var body = new MusicAssistantRepeatRequestDto(
            Command: "player_queues/repeat",
            Args: new MusicAssistantRepeatArgsDto(queueId, mode));
        return PostCommandAsync(body, BridgeJsonContext.Default.MusicAssistantRepeatRequestDto, cancellationToken);
    }

    public Task<bool> SetQueueShuffleAsync(
        string queueId,
        bool shuffleEnabled,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(queueId))
            return Task.FromResult(false);

        var body = new MusicAssistantShuffleRequestDto(
            Command: "player_queues/shuffle",
            Args: new MusicAssistantShuffleArgsDto(queueId, shuffleEnabled));
        return PostCommandAsync(body, BridgeJsonContext.Default.MusicAssistantShuffleRequestDto, cancellationToken);
    }

    public async Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return false;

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

        using var req = CreateApiRequest(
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

    public async Task<ArtworkFetchResult> GetArtworkAsync(
        Uri artworkUri,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(ArtworkFetchStatus.NotConfigured);

        using var req = new HttpRequestMessage(HttpMethod.Get, artworkUri);
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        try
        {
            using var res = await httpClient.SendAsync(
                req,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return new(ArtworkFetchStatus.NotFound);

            if (!res.IsSuccessStatusCode)
                return new(ArtworkFetchStatus.UpstreamError);

            var mediaType = res.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(mediaType) || !AllowedArtworkContentTypes.Contains(mediaType))
                return new(ArtworkFetchStatus.UpstreamError);

            if (res.Content.Headers.ContentLength > MaxArtworkBytes)
                return new(ArtworkFetchStatus.UpstreamError);

            await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[ArtworkReadBufferSize];
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + bytesRead > MaxArtworkBytes)
                    return new(ArtworkFetchStatus.UpstreamError);

                buffer.Write(chunk, 0, bytesRead);
            }

            if (buffer.Length == 0)
                return new(ArtworkFetchStatus.NotFound);

            return new(ArtworkFetchStatus.Ok, buffer.ToArray(), mediaType);
        }
        catch (HttpRequestException ex)
        {
            LogArtworkFetchFailed(logger, ex);
            return new(ArtworkFetchStatus.UpstreamError);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogArtworkFetchTimedOut(logger, ex);
            return new(ArtworkFetchStatus.UpstreamError);
        }
    }

    private HttpRequestMessage CreateApiRequest<T>(T body, JsonTypeInfo<T> typeInfo)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "api");
        if (!string.IsNullOrEmpty(cfg.Value.MusicAssistant.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Value.MusicAssistant.Token);

        req.Content = JsonContent.Create(body, typeInfo);
        return req;
    }

    private async Task<bool> PostCommandAsync<T>(
        T body,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        using var req = CreateApiRequest(body, typeInfo);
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

    private static MusicAssistantQueueProbeResult ParseActiveQueue(
        JsonElement queueElement,
        string fallbackPlayerId)
    {
        var queueId = ReadStringProperty(queueElement, "queue_id") ?? fallbackPlayerId;
        var currentIndex = ReadNonNegativeIntProperty(queueElement, "current_index");
        var hasCurrentItem = queueElement.TryGetProperty("current_item", out var currentItem) &&
            currentItem.ValueKind == JsonValueKind.Object;
        var hasQueuedItems = queueElement.TryGetProperty("items", out var itemsProp) &&
            ((itemsProp.ValueKind == JsonValueKind.Number && itemsProp.TryGetInt32(out var count) && count > 0) ||
             (itemsProp.ValueKind == JsonValueKind.Array && itemsProp.GetArrayLength() > 0));

        return new(
            hasCurrentItem || hasQueuedItems
                ? MusicAssistantQueueProbeStatus.Ready
                : MusicAssistantQueueProbeStatus.Empty,
            queueId,
            currentIndex);
    }

    private static string? ReadStringProperty(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;

        var value = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int? ReadNonNegativeIntProperty(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.Number &&
        prop.TryGetInt32(out var value) &&
        value >= 0
            ? value
            : null;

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to fetch artwork from Music Assistant.")]
    private static partial void LogArtworkFetchFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Timed out while fetching artwork from Music Assistant.")]
    private static partial void LogArtworkFetchTimedOut(ILogger logger, Exception exception);
}
