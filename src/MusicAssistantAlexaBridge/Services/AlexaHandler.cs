using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Serialization;

namespace MusicAssistantAlexaBridge.Services;

public sealed class AlexaHandler(
    IOptions<BridgeOptions> cfg,
    IDeviceStore deviceStore,
    IPlaybackStateStore playbackStore,
    IInvocationLogStore logStore,
    IMusicAssistantClient maClient,
    IAlexaSignatureVerifier verifier,
    IAlexaSpeechLocalizer speechLocalizer,
    TimeProvider? timeProvider = null) : IAlexaHandler
{
    private const int MaxRequestBodyBytes = 256 * 1024;
    private static readonly TimeSpan DeferredResumeDelay = TimeSpan.FromMilliseconds(150);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IResult> HandleAsync(
        HttpRequest req,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cfg.Value.Alexa.SkillId))
            return Results.Problem(
                "Bridge:Alexa:SkillId is not configured. Complete Alexa setup and restart the service.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        var rawBody = await ReadRequestBodyAsync(req, cancellationToken);
        if (rawBody is null)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        if (!TryDeserializeRequest(rawBody, out var skillRequest, out var parseError))
            return parseError;

        if (cfg.Value.Alexa.VerifySignature)
        {
            var verification = await verifier.VerifyAsync(req, rawBody, skillRequest.Request?.Timestamp, cancellationToken);
            if (!verification.IsValid)
            {
                logStore.AddLog("Security", null, null, $"Blocked: {verification.ErrorMessage}");
                return Results.Unauthorized();
            }
        }

        var appId = skillRequest.Context?.System?.Application?.ApplicationId
            ?? skillRequest.Session?.Application?.ApplicationId;
        var deviceId = skillRequest.Context?.System?.Device?.DeviceId;
        if (!string.Equals(appId, cfg.Value.Alexa.SkillId, StringComparison.Ordinal))
        {
            logStore.AddLog("Security", null, deviceId, "Skill ID is missing or unauthorized");
            return Results.Unauthorized();
        }

        var requestBody = skillRequest.Request;
        if (requestBody is null || string.IsNullOrWhiteSpace(requestBody.Type))
            return Results.Problem("Alexa request type is missing.", statusCode: StatusCodes.Status400BadRequest);

        var reqType = requestBody.Type;
        await deviceStore.TouchDeviceAsync(deviceId, requestBody.Locale, cancellationToken);
        var mappedPlayerId = (await deviceStore.GetDeviceAsync(deviceId, cancellationToken))?.PlayerId;

        return await DispatchRequestAsync(requestBody, reqType, deviceId, mappedPlayerId, cancellationToken);
    }

    private static async Task<byte[]?> ReadRequestBodyAsync(
        HttpRequest req,
        CancellationToken cancellationToken)
    {
        if (req.ContentLength is > MaxRequestBodyBytes)
            return null;

        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await req.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (ms.Length + read > MaxRequestBodyBytes)
                return null;
            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static bool TryDeserializeRequest(
        byte[] rawBody,
        [NotNullWhen(true)] out AlexaSkillRequestDto? skillRequest,
        [NotNullWhen(false)] out IResult? errorResult)
    {
        skillRequest = null;
        try
        {
            var parsed = JsonSerializer.Deserialize(
                rawBody,
                AlexaJsonContext.Default.AlexaSkillRequestDto);
            if (parsed is null)
            {
                errorResult = Results.Problem("Invalid Alexa request.", statusCode: StatusCodes.Status400BadRequest);
                return false;
            }

            skillRequest = parsed;
            errorResult = null;
            return true;
        }
        catch (JsonException)
        {
            errorResult = Results.Problem("Invalid JSON.", statusCode: StatusCodes.Status400BadRequest);
            return false;
        }
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> DispatchRequestAsync(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId,
        string? mappedPlayerId,
        CancellationToken cancellationToken)
    {
        var speech = speechLocalizer.GetSpeech(requestBody.Locale);

        if (reqType.StartsWith("AudioPlayer.", StringComparison.Ordinal))
            return HandleAudioPlayerRequest(requestBody, reqType, deviceId);

        return reqType switch
        {
            "SessionEndedRequest" or "System.ExceptionEncountered" =>
                Acknowledge(reqType, deviceId, "OK"),

            "IntentRequest" =>
                await HandleIntentRequestAsync(requestBody, reqType, deviceId, mappedPlayerId, speech, cancellationToken),

            "LaunchRequest" =>
                PlayLatestResponse(reqType, null, deviceId, mappedPlayerId, speech),

            _ => Acknowledge(reqType, deviceId, "Unsupported request type")
        };
    }

    private JsonHttpResult<AlexaSkillResponseDto> Acknowledge(string reqType, string? deviceId, string result)
    {
        logStore.AddLog(reqType, null, deviceId, result);
        return EmptyResponse();
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandleAudioPlayerRequest(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId)
    {
        switch (reqType)
        {
            case "AudioPlayer.PlaybackStarted":
                playbackStore.UpdateDevicePlayback(deviceId, "Playing", requestBody.Token);
                break;

            case "AudioPlayer.PlaybackStopped":
                var offset = requestBody.OffsetInMilliseconds ?? 0;
                playbackStore.UpdatePlaybackOffset(requestBody.Token, offset);
                playbackStore.UpdateDevicePlayback(deviceId, "Stopped", requestBody.Token, offset);
                break;

            case "AudioPlayer.PlaybackFinished":
                playbackStore.UpdateDevicePlayback(deviceId, "Finished", requestBody.Token);
                break;
        }

        logStore.AddLog(reqType, null, deviceId, "OK");
        return EmptyResponse();
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleIntentRequestAsync(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId,
        string? mappedPlayerId,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        var intentName = requestBody.Intent?.Name ?? "";
        var playerId = string.IsNullOrWhiteSpace(mappedPlayerId)
            ? playbackStore.LatestStream?.PlayerId
            : mappedPlayerId;

        return intentName switch
        {
            "PlayMusicIntent" or "PlayAudio" =>
                PlayLatestResponse(reqType, intentName, deviceId, mappedPlayerId, speech),

            "AMAZON.PauseIntent" or "AMAZON.StopIntent" or "AMAZON.CancelIntent" =>
                await HandleStopOrPauseIntentAsync(reqType, intentName, deviceId, playerId, cancellationToken),

            "AMAZON.NextIntent" or "AMAZON.PreviousIntent" =>
                await HandleTrackSkipIntentAsync(reqType, intentName, deviceId, playerId, speech, cancellationToken),

            "AMAZON.ResumeIntent" =>
                await HandleResumeIntentAsync(reqType, intentName, deviceId, playerId, speech, cancellationToken),

            "AMAZON.HelpIntent" =>
                HandleHelpIntent(reqType, intentName, deviceId, speech),

            _ => HandleUnknownIntent(reqType, intentName, deviceId, speech)
        };
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleStopOrPauseIntentAsync(
        string reqType,
        string intentName,
        string? deviceId,
        string? playerId,
        CancellationToken cancellationToken)
    {
        var isPause = intentName == "AMAZON.PauseIntent";
        var command = isPause ? "pause" : "stop";
        playbackStore.NextPlayerActionTicket(playerId);
        await SyncCommandToMusicAssistantAsync(deviceId, playerId, command, "halt", cancellationToken);

        playbackStore.UpdateDevicePlayback(deviceId, isPause ? "Paused" : "Stopped");
        logStore.AddLog(reqType, intentName, deviceId, "AudioPlayer.Stop");
        return StopResponse();
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleTrackSkipIntentAsync(
        string reqType,
        string intentName,
        string? deviceId,
        string? playerId,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        var command = intentName == "AMAZON.NextIntent" ? "next" : "previous";
        var commandSent = !string.IsNullOrWhiteSpace(playerId) &&
            await maClient.SendPlayerCommandAsync(playerId, command, cancellationToken);
        logStore.AddLog(
            reqType,
            intentName,
            deviceId,
            commandSent ? $"MA {command}" : $"MA {command} failed");

        return commandSent
            ? AlexaResponse(new AlexaSkillResponseDto("1.0", new AlexaResponseBodyDto(ShouldEndSession: true)))
            : SpeechResponse(speech.CannotControlPlayer, endSession: true);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleResumeIntentAsync(
        string reqType,
        string intentName,
        string? deviceId,
        string? playerId,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(playerId) && maClient.IsConfigured)
        {
            var queue = await maClient.GetActiveQueueAsync(playerId, cancellationToken);
            if (queue.IsReachable)
            {
                if (!queue.HasItems || string.IsNullOrWhiteSpace(queue.QueueId))
                {
                    logStore.AddLog(reqType, intentName, deviceId, "No active queue");
                    return SpeechResponse(speech.NoActiveStream, endSession: true);
                }

                var ticket = playbackStore.NextPlayerActionTicket(playerId);
                _ = RunDeferredQueueResumeAsync(playerId, queue.QueueId, ticket);
                logStore.AddLog(reqType, intentName, deviceId, "MA queue resume");
                return AlexaResponse(new AlexaSkillResponseDto("1.0", new AlexaResponseBodyDto(ShouldEndSession: true)));
            }
        }

        return PlayLatestResponse(reqType, intentName, deviceId, playerId, speech, resume: true);
    }

    private async Task RunDeferredQueueResumeAsync(string playerId, string queueId, long ticket)
    {
        await Task.Delay(DeferredResumeDelay, _timeProvider);
        if (!playbackStore.IsCurrentPlayerActionTicket(playerId, ticket))
            return;

        await maClient.ResumeQueueAsync(queueId);
    }

    private async Task SyncCommandToMusicAssistantAsync(
        string? deviceId,
        string? playerId,
        string command,
        string echoKey,
        CancellationToken cancellationToken)
    {
        if (playbackStore.TryConsumePlayerCommandEcho(deviceId, echoKey) ||
            string.IsNullOrWhiteSpace(playerId))
            return;

        playbackStore.MarkPlayerCommandSent(deviceId, echoKey);
        if (!await maClient.SendPlayerCommandAsync(playerId, command, cancellationToken))
            playbackStore.TryConsumePlayerCommandEcho(deviceId, echoKey);
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandleHelpIntent(
        string reqType,
        string intentName,
        string? deviceId,
        AlexaSpeechStrings speech)
    {
        logStore.AddLog(reqType, intentName, deviceId, "Help");
        return SpeechResponse(speech.Help, endSession: false);
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandleUnknownIntent(
        string reqType,
        string intentName,
        string? deviceId,
        AlexaSpeechStrings speech)
    {
        logStore.AddLog(reqType, string.IsNullOrWhiteSpace(intentName) ? null : intentName, deviceId, "Unhandled intent");
        return SpeechResponse(speech.Fallback, endSession: false);
    }

    private JsonHttpResult<AlexaSkillResponseDto> PlayLatestResponse(
        string reqType,
        string? intentName,
        string? deviceId,
        string? mappedPlayerId,
        AlexaSpeechStrings speech,
        bool resume = false)
    {
        var current = ResolveStreamForDevice(deviceId, mappedPlayerId, resume);
        if (current is null)
        {
            logStore.AddLog(reqType, intentName, deviceId, "No active stream");
            return SpeechResponse(speech.NoActiveStream, endSession: true);
        }

        if (!resume)
            playbackStore.NextPlayerActionTicket(mappedPlayerId ?? current.PlayerId);

        logStore.AddLog(reqType, intentName, deviceId, $"Play: {current.Title ?? "Music Assistant track"}");
        var token = current.Token ?? Guid.NewGuid().ToString("N");
        var deviceStream = current with { Token = token };
        playbackStore.TrackDevicePlayback(deviceId, deviceStream, "Starting");

        var offset = resume &&
            current.OffsetInMilliseconds >= 0 &&
            !IsOneShotMusicAssistantStream(current.StreamUrl)
                ? current.OffsetInMilliseconds
                : 0;
        var art = string.IsNullOrWhiteSpace(current.ImageUrl)
            ? null
            : new AlexaImageSourcesDto([new AlexaImageSourceDto(current.ImageUrl)]);

        var playDirective = new AlexaAudioPlayerPlayDirectiveDto(
            Type: "AudioPlayer.Play",
            PlayBehavior: "REPLACE_ALL",
            AudioItem: new AlexaAudioItemDto(
                Stream: new AlexaAudioStreamDto(token, current.StreamUrl, offset),
                Metadata: new AlexaAudioMetadataDto(
                    Title: current.Title ?? "Music Assistant",
                    Subtitle: current.Artist ?? current.Album ?? "",
                    Art: art)));

        return AlexaResponse(new AlexaSkillResponseDto(
            Version: "1.0",
            Response: new AlexaResponseBodyDto(
                ShouldEndSession: true,
                Directives: [playDirective])));
    }

    private StreamPayloadDto? ResolveStreamForDevice(
        string? deviceId,
        string? mappedPlayerId,
        bool resume)
    {
        if (resume)
        {
            if (playbackStore.GetDevicePlayback(deviceId)?.Stream is { } deviceStream)
                return deviceStream;
            if (playbackStore.GetPlayerStream(mappedPlayerId) is { } resumedPlayerStream)
                return resumedPlayerStream;
            return playbackStore.LatestStream;
        }

        var latest = playbackStore.LatestStream;
        var playerStream = playbackStore.GetPlayerStream(mappedPlayerId);
        if (playerStream is null)
            return latest;

        if (latest is not null &&
            string.IsNullOrWhiteSpace(latest.PlayerId) &&
            latest.UpdatedAtUtc > playerStream.UpdatedAtUtc)
            return latest;

        return playerStream;
    }

    private static bool IsOneShotMusicAssistantStream(string? streamUrl)
    {
        if (!Uri.TryCreate(streamUrl, UriKind.Absolute, out var uri))
            return false;

        var path = uri.AbsolutePath;
        return path.StartsWith("/flow/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/single/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/source/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/pluginsource/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/announcement/", StringComparison.OrdinalIgnoreCase);
    }

    private static JsonHttpResult<AlexaSkillResponseDto> StopResponse() => AlexaResponse(new AlexaSkillResponseDto(
        Version: "1.0",
        Response: new AlexaResponseBodyDto(
            ShouldEndSession: true,
            Directives: [new AlexaAudioPlayerStopDirectiveDto("AudioPlayer.Stop")])));

    private static JsonHttpResult<AlexaSkillResponseDto> SpeechResponse(string text, bool endSession) => AlexaResponse(new AlexaSkillResponseDto(
        Version: "1.0",
        Response: new AlexaResponseBodyDto(
            ShouldEndSession: endSession,
            OutputSpeech: new AlexaOutputSpeechDto("PlainText", text))));

    private static JsonHttpResult<AlexaSkillResponseDto> EmptyResponse() =>
        AlexaResponse(new AlexaSkillResponseDto("1.0", new AlexaResponseBodyDto()));

    private static JsonHttpResult<AlexaSkillResponseDto> AlexaResponse(AlexaSkillResponseDto response) =>
        TypedResults.Json(response, AlexaJsonContext.Default.AlexaSkillResponseDto);
}
