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
    IDeviceAutoPairer autoPairer,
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

        await deviceStore.TouchDeviceAsync(deviceId, requestBody.Locale, cancellationToken);
        var device = await deviceStore.GetDeviceAsync(deviceId, cancellationToken);
        var supportsAudioPlayer = SupportsAudioPlayer(skillRequest.Context?.System?.Device);

        return await DispatchRequestAsync(requestBody, requestBody.Type, deviceId, device, supportsAudioPlayer, cancellationToken);
    }

    private static bool SupportsAudioPlayer(AlexaDeviceDto? device) =>
        device?.SupportedInterfaces is null || device.SupportedInterfaces.ContainsKey("AudioPlayer");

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
        DeviceMappingDto? device,
        bool supportsAudioPlayer,
        CancellationToken cancellationToken)
    {
        var speech = speechLocalizer.GetSpeech(requestBody.Locale);

        return reqType switch
        {
            var type when type.StartsWith("AudioPlayer.", StringComparison.Ordinal) =>
                HandleAudioPlayerRequest(requestBody, reqType, deviceId, device?.PlayerId),

            var type when type.StartsWith("PlaybackController.", StringComparison.Ordinal) =>
                await HandlePlaybackControllerRequestAsync(reqType, deviceId, device, supportsAudioPlayer, cancellationToken),

            "SessionEndedRequest" or "System.ExceptionEncountered" =>
                Acknowledge(reqType, deviceId, "OK"),

            "IntentRequest" =>
                await HandleIntentRequestAsync(requestBody, reqType, deviceId, device, supportsAudioPlayer, speech, cancellationToken),

            "LaunchRequest" =>
                await PlayLatestForDeviceAsync(reqType, null, deviceId, device, supportsAudioPlayer, speech, cancellationToken),

            _ => Acknowledge(reqType, deviceId, "Unsupported request type")
        };
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandleAudioPlayerRequest(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId,
        string? mappedPlayerId) => reqType switch
        {
            "AudioPlayer.PlaybackStarted" => HandlePlaybackStarted(requestBody, reqType, deviceId),
            "AudioPlayer.PlaybackStopped" => HandlePlaybackStopped(requestBody, reqType, deviceId),
            "AudioPlayer.PlaybackFinished" => HandlePlaybackFinished(requestBody, reqType, deviceId),
            "AudioPlayer.PlaybackNearlyFinished" => HandlePlaybackNearlyFinished(requestBody, reqType, deviceId, mappedPlayerId),
            "AudioPlayer.PlaybackFailed" => HandlePlaybackFailed(requestBody, reqType, deviceId),
            _ => Acknowledge(reqType, deviceId, "OK")
        };

    private JsonHttpResult<AlexaSkillResponseDto> HandlePlaybackStarted(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId)
    {
        playbackStore.UpdateDevicePlayback(deviceId, DevicePlaybackStatus.Playing, requestBody.Token);
        return Acknowledge(reqType, deviceId, "OK");
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandlePlaybackStopped(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId)
    {
        var offset = requestBody.OffsetInMilliseconds ?? 0;
        playbackStore.UpdatePlaybackOffset(requestBody.Token, offset);
        playbackStore.UpdateDevicePlayback(deviceId, DevicePlaybackStatus.Stopped, requestBody.Token, offset);
        return Acknowledge(reqType, deviceId, "OK");
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandlePlaybackFinished(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId)
    {
        playbackStore.UpdateDevicePlayback(deviceId, DevicePlaybackStatus.Finished, requestBody.Token);
        return Acknowledge(reqType, deviceId, "OK");
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandlePlaybackNearlyFinished(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId,
        string? mappedPlayerId)
    {
        var nextStream = playbackStore.GetPlayerStream(mappedPlayerId) ?? playbackStore.LatestStream;
        if (string.IsNullOrWhiteSpace(requestBody.Token) ||
            nextStream is not { Token: { Length: > 0 } nextToken } ||
            string.Equals(nextToken, requestBody.Token, StringComparison.Ordinal) ||
            IsOneShotMusicAssistantStream(nextStream.StreamUrl))
            return Acknowledge(reqType, deviceId, "OK");

        logStore.AddLog(reqType, null, deviceId, $"Enqueue: {nextStream.Title ?? "Music Assistant track"}");
        return PlayDirectiveResponse(
            nextStream,
            nextToken,
            playBehavior: "ENQUEUE",
            offset: 0,
            expectedPreviousToken: requestBody.Token,
            includeEndSession: false);
    }

    private JsonHttpResult<AlexaSkillResponseDto> HandlePlaybackFailed(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId)
    {
        playbackStore.UpdateDevicePlayback(deviceId, DevicePlaybackStatus.Stopped, requestBody.Token);
        return Acknowledge(reqType, deviceId, FormatPlaybackError(requestBody.Error));
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandlePlaybackControllerRequestAsync(
        string reqType,
        string? deviceId,
        DeviceMappingDto? device,
        bool supportsAudioPlayer,
        CancellationToken cancellationToken)
    {
        var playerId = ResolvePlayerId(device?.PlayerId);

        return reqType switch
        {
            "PlaybackController.PlayCommandIssued" when !supportsAudioPlayer =>
                Acknowledge(reqType, deviceId, "AudioPlayer not supported"),

            "PlaybackController.PlayCommandIssued" =>
                await HandleResumeAsync(
                    reqType,
                    null,
                    deviceId,
                    await autoPairer.ResolveOrAutoPairPlayerIdAsync(deviceId, device, cancellationToken)
                        ?? playbackStore.LatestStream?.PlayerId,
                    supportsAudioPlayer,
                    speech: null,
                    cancellationToken),

            "PlaybackController.PauseCommandIssued" =>
                await HandleHaltAsync(reqType, null, deviceId, playerId, isPause: true, includeEndSession: false, cancellationToken),

            "PlaybackController.NextCommandIssued" =>
                await HandleNextAsync(reqType, null, deviceId, playerId, speech: null, cancellationToken),

            "PlaybackController.PreviousCommandIssued" =>
                await HandlePreviousAsync(reqType, null, deviceId, playerId, speech: null, cancellationToken),

            _ => Acknowledge(reqType, deviceId, "Unsupported request type")
        };
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleIntentRequestAsync(
        AlexaRequestBodyDto requestBody,
        string reqType,
        string? deviceId,
        DeviceMappingDto? device,
        bool supportsAudioPlayer,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        var intentName = requestBody.Intent?.Name ?? "";
        var playerId = ResolvePlayerId(device?.PlayerId);

        return intentName switch
        {
            "PlayMusicIntent" or "PlayAudio" =>
                await PlayLatestForDeviceAsync(reqType, intentName, deviceId, device, supportsAudioPlayer, speech, cancellationToken),

            "AMAZON.PauseIntent" or "AMAZON.StopIntent" or "AMAZON.CancelIntent" =>
                await HandleHaltAsync(
                    reqType,
                    intentName,
                    deviceId,
                    playerId,
                    isPause: intentName == "AMAZON.PauseIntent",
                    includeEndSession: true,
                    cancellationToken),

            "AMAZON.NextIntent" =>
                await HandleNextAsync(reqType, intentName, deviceId, playerId, speech, cancellationToken),

            "AMAZON.PreviousIntent" =>
                await HandlePreviousAsync(reqType, intentName, deviceId, playerId, speech, cancellationToken),

            "AMAZON.StartOverIntent" =>
                await HandleStartOverIntentAsync(reqType, intentName, deviceId, playerId, supportsAudioPlayer, speech, cancellationToken),

            "AMAZON.ResumeIntent" =>
                await HandleResumeAsync(reqType, intentName, deviceId, playerId, supportsAudioPlayer, speech, cancellationToken),

            "AMAZON.LoopOnIntent" =>
                await HandleQueueModeIntentAsync(
                    reqType,
                    intentName,
                    deviceId,
                    playerId,
                    speech,
                    queueId => maClient.SetQueueRepeatAsync(queueId, MusicAssistantRepeatMode.All, cancellationToken),
                    "MA repeat all",
                    cancellationToken),

            "AMAZON.LoopOffIntent" =>
                await HandleQueueModeIntentAsync(
                    reqType,
                    intentName,
                    deviceId,
                    playerId,
                    speech,
                    queueId => maClient.SetQueueRepeatAsync(queueId, MusicAssistantRepeatMode.Off, cancellationToken),
                    "MA repeat off",
                    cancellationToken),

            "AMAZON.ShuffleOnIntent" =>
                await HandleQueueModeIntentAsync(
                    reqType,
                    intentName,
                    deviceId,
                    playerId,
                    speech,
                    queueId => maClient.SetQueueShuffleAsync(queueId, true, cancellationToken),
                    "MA shuffle on",
                    cancellationToken),

            "AMAZON.ShuffleOffIntent" =>
                await HandleQueueModeIntentAsync(
                    reqType,
                    intentName,
                    deviceId,
                    playerId,
                    speech,
                    queueId => maClient.SetQueueShuffleAsync(queueId, false, cancellationToken),
                    "MA shuffle off",
                    cancellationToken),

            "AMAZON.HelpIntent" =>
                HandleHelpIntent(reqType, intentName, deviceId, speech),

            _ => HandleUnknownIntent(reqType, intentName, deviceId, speech)
        };
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> PlayLatestForDeviceAsync(
        string reqType,
        string? intentName,
        string? deviceId,
        DeviceMappingDto? device,
        bool supportsAudioPlayer,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        if (!supportsAudioPlayer)
            return AudioNotSupportedResponse(reqType, intentName, deviceId, speech);

        var mappedPlayerId = await autoPairer.ResolveOrAutoPairPlayerIdAsync(deviceId, device, cancellationToken);
        return PlayLatestResponse(reqType, intentName, deviceId, mappedPlayerId, speech);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleHaltAsync(
        string reqType,
        string? intentName,
        string? deviceId,
        string? playerId,
        bool isPause,
        bool includeEndSession,
        CancellationToken cancellationToken)
    {
        var command = isPause ? MusicAssistantPlayerCommand.Pause : MusicAssistantPlayerCommand.Stop;
        playbackStore.NextPlayerActionTicket(playerId);
        await SyncCommandToMusicAssistantAsync(deviceId, playerId, command, PlayerCommandEchoKey.Halt, cancellationToken);

        playbackStore.UpdateDevicePlayback(deviceId, isPause ? DevicePlaybackStatus.Paused : DevicePlaybackStatus.Stopped);
        logStore.AddLog(reqType, intentName, deviceId, "AudioPlayer.Stop");
        return StopResponse(includeEndSession);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleNextAsync(
        string reqType,
        string? intentName,
        string? deviceId,
        string? playerId,
        AlexaSpeechStrings? speech,
        CancellationToken cancellationToken)
    {
        var commandSent = !string.IsNullOrWhiteSpace(playerId) &&
            await maClient.SendPlayerCommandAsync(playerId, MusicAssistantPlayerCommand.Next, cancellationToken);
        logStore.AddLog(reqType, intentName, deviceId, commandSent ? "MA next" : "MA next failed");

        return commandSent
            ? SilentControlSuccessResponse(includeEndSession: speech is not null)
            : ControlFailedResponse(speech);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandlePreviousAsync(
        string reqType,
        string? intentName,
        string? deviceId,
        string? playerId,
        AlexaSpeechStrings? speech,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(playerId))
        {
            logStore.AddLog(reqType, intentName, deviceId, "MA previous failed");
            return ControlFailedResponse(speech);
        }

        if (maClient.IsConfigured &&
            await maClient.GetActiveQueueAsync(playerId, cancellationToken) is
            { Status: MusicAssistantQueueProbeStatus.Ready, QueueId: { Length: > 0 } queueId, CurrentIndex: int currentIndex })
        {
            var targetIndex = Math.Max(currentIndex - 1, 0);
            if (await maClient.PlayQueueIndexAsync(queueId, targetIndex, cancellationToken))
            {
                logStore.AddLog(reqType, intentName, deviceId, $"MA play_index {targetIndex}");
                return SilentControlSuccessResponse(includeEndSession: speech is not null);
            }
        }

        var fallbackSent = await maClient.SendPlayerCommandAsync(playerId, MusicAssistantPlayerCommand.Previous, cancellationToken);
        logStore.AddLog(reqType, intentName, deviceId, fallbackSent ? "MA previous" : "MA previous failed");

        return fallbackSent
            ? SilentControlSuccessResponse(includeEndSession: speech is not null)
            : ControlFailedResponse(speech);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleStartOverIntentAsync(
        string reqType,
        string intentName,
        string? deviceId,
        string? playerId,
        bool supportsAudioPlayer,
        AlexaSpeechStrings speech,
        CancellationToken cancellationToken)
    {
        if (!maClient.IsConfigured)
            return supportsAudioPlayer
                ? PlayLatestResponse(reqType, intentName, deviceId, playerId, speech, resume: false)
                : AudioNotSupportedResponse(reqType, intentName, deviceId, speech);

        if (!string.IsNullOrWhiteSpace(playerId))
        {
            if (await maClient.GetActiveQueueAsync(playerId, cancellationToken) is
                { Status: MusicAssistantQueueProbeStatus.Ready, QueueId: { Length: > 0 } queueId, CurrentIndex: int currentIndex } &&
                await maClient.PlayQueueIndexAsync(queueId, currentIndex, cancellationToken))
                return LogAndEndSession(reqType, intentName, deviceId, $"MA start over ({currentIndex})");

            if (await maClient.SendPlayerCommandAsync(playerId, MusicAssistantPlayerCommand.Previous, cancellationToken))
                return LogAndEndSession(reqType, intentName, deviceId, "MA previous (start over)");
        }

        return LogAndCannotControl(reqType, intentName, deviceId, "MA start over failed", speech);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleResumeAsync(
        string reqType,
        string? intentName,
        string? deviceId,
        string? playerId,
        bool supportsAudioPlayer,
        AlexaSpeechStrings? speech,
        CancellationToken cancellationToken)
    {
        if (!supportsAudioPlayer)
            return AudioNotSupportedResponse(reqType, intentName, deviceId, speech);

        if (!string.IsNullOrWhiteSpace(playerId) && maClient.IsConfigured)
        {
            return await maClient.GetActiveQueueAsync(playerId, cancellationToken) switch
            {
                { Status: MusicAssistantQueueProbeStatus.Empty } =>
                    NoActiveQueueResponse(reqType, intentName, deviceId, speech),

                { Status: MusicAssistantQueueProbeStatus.Ready, QueueId: { Length: > 0 } queueId } =>
                    ScheduleQueueResumeResponse(reqType, intentName, deviceId, playerId, queueId, includeEndSession: speech is not null),

                _ => PlayLatestResponse(reqType, intentName, deviceId, playerId, speech, resume: true)
            };
        }

        return PlayLatestResponse(reqType, intentName, deviceId, playerId, speech, resume: true);
    }

    private async Task<JsonHttpResult<AlexaSkillResponseDto>> HandleQueueModeIntentAsync(
        string reqType,
        string intentName,
        string? deviceId,
        string? playerId,
        AlexaSpeechStrings speech,
        Func<string, Task<bool>> applyModeAsync,
        string actionLabel,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(playerId) || !maClient.IsConfigured)
            return LogAndCannotControl(reqType, intentName, deviceId, $"{actionLabel} failed", speech);

        return await maClient.GetActiveQueueAsync(playerId, cancellationToken) switch
        {
            { Status: MusicAssistantQueueProbeStatus.Empty } =>
                NoActiveQueueResponse(reqType, intentName, deviceId, speech),

            { Status: MusicAssistantQueueProbeStatus.Ready, QueueId: { Length: > 0 } queueId } =>
                await applyModeAsync(queueId)
                    ? LogAndEndSession(reqType, intentName, deviceId, actionLabel)
                    : LogAndCannotControl(reqType, intentName, deviceId, $"{actionLabel} failed", speech),

            _ => LogAndCannotControl(reqType, intentName, deviceId, $"{actionLabel} failed", speech)
        };
    }

    private JsonHttpResult<AlexaSkillResponseDto> ScheduleQueueResumeResponse(
        string reqType,
        string? intentName,
        string? deviceId,
        string playerId,
        string queueId,
        bool includeEndSession)
    {
        var ticket = playbackStore.NextPlayerActionTicket(playerId);
        _ = RunDeferredQueueResumeAsync(playerId, queueId, ticket);
        logStore.AddLog(reqType, intentName, deviceId, "MA queue resume");
        return SilentControlSuccessResponse(includeEndSession);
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
        MusicAssistantPlayerCommand command,
        PlayerCommandEchoKey echoKey,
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
        AlexaSpeechStrings? speech,
        bool resume = false)
    {
        var current = ResolveStreamForDevice(deviceId, mappedPlayerId, resume);
        if (current is null)
        {
            logStore.AddLog(reqType, intentName, deviceId, "No active stream");
            return speech is null ? EmptyResponse() : SpeechResponse(speech.NoActiveStream, endSession: true);
        }

        if (!resume)
            playbackStore.NextPlayerActionTicket(mappedPlayerId ?? current.PlayerId);

        logStore.AddLog(reqType, intentName, deviceId, $"Play: {current.Title ?? "Music Assistant track"}");
        var token = current.Token ?? Guid.NewGuid().ToString("N");
        var deviceStream = current with { Token = token };
        playbackStore.TrackDevicePlayback(deviceId, deviceStream, DevicePlaybackStatus.Starting);

        var offset = resume &&
            current.OffsetInMilliseconds >= 0 &&
            !IsOneShotMusicAssistantStream(current.StreamUrl)
                ? current.OffsetInMilliseconds
                : 0;

        return PlayDirectiveResponse(
            current,
            token,
            playBehavior: "REPLACE_ALL",
            offset,
            expectedPreviousToken: null,
            includeEndSession: speech is not null);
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

        return latest is not null &&
            string.IsNullOrWhiteSpace(latest.PlayerId) &&
            latest.UpdatedAtUtc > playerStream.UpdatedAtUtc
                ? latest
                : playerStream;
    }

    private string? ResolvePlayerId(string? mappedPlayerId) =>
        string.IsNullOrWhiteSpace(mappedPlayerId)
            ? playbackStore.LatestStream?.PlayerId
            : mappedPlayerId;

    private JsonHttpResult<AlexaSkillResponseDto> Acknowledge(string reqType, string? deviceId, string result)
    {
        logStore.AddLog(reqType, null, deviceId, result);
        return EmptyResponse();
    }

    private JsonHttpResult<AlexaSkillResponseDto> AudioNotSupportedResponse(
        string reqType,
        string? intentName,
        string? deviceId,
        AlexaSpeechStrings? speech)
    {
        logStore.AddLog(reqType, intentName, deviceId, "AudioPlayer not supported");
        return speech is null ? EmptyResponse() : SpeechResponse(speech.AudioNotSupported, endSession: true);
    }

    private JsonHttpResult<AlexaSkillResponseDto> NoActiveQueueResponse(
        string reqType,
        string? intentName,
        string? deviceId,
        AlexaSpeechStrings? speech)
    {
        logStore.AddLog(reqType, intentName, deviceId, "No active queue");
        return speech is null ? EmptyResponse() : SpeechResponse(speech.NoActiveStream, endSession: true);
    }

    private JsonHttpResult<AlexaSkillResponseDto> LogAndEndSession(
        string reqType,
        string? intentName,
        string? deviceId,
        string result)
    {
        logStore.AddLog(reqType, intentName, deviceId, result);
        return EndSessionResponse();
    }

    private JsonHttpResult<AlexaSkillResponseDto> LogAndCannotControl(
        string reqType,
        string? intentName,
        string? deviceId,
        string result,
        AlexaSpeechStrings speech)
    {
        logStore.AddLog(reqType, intentName, deviceId, result);
        return SpeechResponse(speech.CannotControlPlayer, endSession: true);
    }

    private static JsonHttpResult<AlexaSkillResponseDto> ControlFailedResponse(AlexaSpeechStrings? speech) =>
        speech is null ? EmptyResponse() : SpeechResponse(speech.CannotControlPlayer, endSession: true);

    private static JsonHttpResult<AlexaSkillResponseDto> SilentControlSuccessResponse(bool includeEndSession) =>
        includeEndSession ? EndSessionResponse() : EmptyResponse();

    private static string FormatPlaybackError(AlexaErrorDto? error) => error switch
    {
        { Type: { Length: > 0 } type, Message: { Length: > 0 } message } => $"Failed: {type} - {message}",
        { Type: { Length: > 0 } type } => $"Failed: {type}",
        { Message: { Length: > 0 } message } => $"Failed: {message}",
        _ => "Failed: Unknown error"
    };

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

    private static JsonHttpResult<AlexaSkillResponseDto> PlayDirectiveResponse(
        StreamPayloadDto stream,
        string token,
        string playBehavior,
        long offset,
        string? expectedPreviousToken,
        bool includeEndSession)
    {
        var art = string.IsNullOrWhiteSpace(stream.ImageUrl)
            ? null
            : new AlexaImageSourcesDto([new AlexaImageSourceDto(stream.ImageUrl)]);

        var playDirective = new AlexaAudioPlayerPlayDirectiveDto(
            Type: "AudioPlayer.Play",
            PlayBehavior: playBehavior,
            AudioItem: new AlexaAudioItemDto(
                Stream: new AlexaAudioStreamDto(token, stream.StreamUrl, offset, expectedPreviousToken),
                Metadata: new AlexaAudioMetadataDto(
                    Title: stream.Title ?? "Music Assistant",
                    Subtitle: stream.Artist ?? stream.Album ?? "",
                    Art: art)));

        return AlexaResponse(new AlexaSkillResponseDto(
            Version: "1.0",
            Response: new AlexaResponseBodyDto(
                ShouldEndSession: includeEndSession ? true : null,
                Directives: [playDirective])));
    }

    private static JsonHttpResult<AlexaSkillResponseDto> StopResponse(bool includeEndSession) =>
        AlexaResponse(new AlexaSkillResponseDto(
            Version: "1.0",
            Response: new AlexaResponseBodyDto(
                ShouldEndSession: includeEndSession ? true : null,
                Directives: [new AlexaAudioPlayerStopDirectiveDto("AudioPlayer.Stop")])));

    private static JsonHttpResult<AlexaSkillResponseDto> SpeechResponse(string text, bool endSession) =>
        AlexaResponse(new AlexaSkillResponseDto(
            Version: "1.0",
            Response: new AlexaResponseBodyDto(
                ShouldEndSession: endSession,
                OutputSpeech: new AlexaOutputSpeechDto("PlainText", text))));

    private static JsonHttpResult<AlexaSkillResponseDto> EndSessionResponse() =>
        AlexaResponse(new AlexaSkillResponseDto("1.0", new AlexaResponseBodyDto(ShouldEndSession: true)));

    private static JsonHttpResult<AlexaSkillResponseDto> EmptyResponse() =>
        AlexaResponse(new AlexaSkillResponseDto("1.0", new AlexaResponseBodyDto()));

    private static JsonHttpResult<AlexaSkillResponseDto> AlexaResponse(AlexaSkillResponseDto response) =>
        TypedResults.Json(response, AlexaJsonContext.Default.AlexaSkillResponseDto);
}
