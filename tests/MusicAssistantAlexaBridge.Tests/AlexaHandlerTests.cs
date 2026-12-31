using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class AlexaHandlerTests
{
    [Fact]
    public void Configuration_AllowsStartingBeforeSkillIsCreated()
    {
        var config = new BridgeOptions
        {
            Authentication = new()
            {
                Username = "test",
                Password = "temporary-test-password"
            }
        };
        var validation = new BridgeOptionsValidator().Validate(Options.DefaultName, config);

        Assert.True(validation.Succeeded);
        Assert.Empty(config.Alexa.SkillId);
    }

    [Fact]
    public async Task LaunchRequest_ReturnsAudioPlayerPlayDirective()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using (var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1")))
        {
            Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
            var stream = invocation.Response!.RootElement
                .GetProperty("response")
                .GetProperty("directives")[0]
                .GetProperty("audioItem")
                .GetProperty("stream");
            Assert.Equal("https://media.example.test/track.mp3", stream.GetProperty("url").GetString());
            Assert.Equal("stream-token", stream.GetProperty("token").GetString());
            Assert.Equal(0, stream.GetProperty("offsetInMilliseconds").GetInt64());

            var metadata = invocation.Response.RootElement
                .GetProperty("response")
                .GetProperty("directives")[0]
                .GetProperty("audioItem")
                .GetProperty("metadata");
            Assert.Equal("Test track", metadata.GetProperty("title").GetString());
            Assert.Equal("Test artist", metadata.GetProperty("subtitle").GetString());
            Assert.Equal(
                "https://media.example.test/art.jpg",
                metadata.GetProperty("art").GetProperty("sources")[0].GetProperty("url").GetString());
        }

        var playback = harness.PlaybackStore.GetDevicePlayback("echo-1");
        Assert.Equal(DevicePlaybackStatus.Starting, playback?.Status);
        Assert.Equal("Test track", playback?.Stream.Title);
        Assert.Equal("Test artist", playback?.Stream.Artist);
        Assert.Equal("https://media.example.test/art.jpg", playback?.Stream.ImageUrl);

        using var started = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("AudioPlayer.PlaybackStarted", token: "stream-token", deviceId: "echo-1"));
        Assert.Equal(StatusCodes.Status200OK, started.StatusCode);
        Assert.Equal(DevicePlaybackStatus.Playing, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
    }

    [Fact]
    public async Task LaunchRequest_WithoutActiveStream_ReturnsSpeech()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        harness.PlaybackStore.LatestStream = null;

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var text = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("outputSpeech")
            .GetProperty("text")
            .GetString();
        Assert.Contains("no active audio stream", text, StringComparison.OrdinalIgnoreCase);
        Assert.True(invocation.Response.RootElement.GetProperty("response").GetProperty("shouldEndSession").GetBoolean());
    }

    [Theory]
    [InlineData("PlayMusicIntent")]
    [InlineData("PlayAudio")]
    public async Task PlayMusicIntent_ReturnsAudioPlayerPlayDirective(string intentName)
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: intentName));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var directiveType = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("type")
            .GetString();
        Assert.Equal("AudioPlayer.Play", directiveType);
    }

    [Theory]
    [InlineData("AMAZON.PauseIntent", "pause", DevicePlaybackStatus.Paused)]
    [InlineData("AMAZON.StopIntent", "stop", DevicePlaybackStatus.Stopped)]
    [InlineData("AMAZON.CancelIntent", "stop", DevicePlaybackStatus.Stopped)]
    public async Task StopOrPauseIntent_ForwardsCommandAndReturnsAudioPlayerStop(
        string intentName,
        string expectedMaCommand,
        DevicePlaybackStatus expectedPlaybackStatus)
    {
        string? capturedCommand = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            capturedCommand = doc.RootElement.GetProperty("command").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1"))) { }

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: intentName, deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal($"players/cmd/{expectedMaCommand}", capturedCommand);
        Assert.Equal(expectedPlaybackStatus, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
        var directiveType = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("type")
            .GetString();
        Assert.Equal("AudioPlayer.Stop", directiveType);
    }

    [Theory]
    [InlineData("AMAZON.NextIntent", "next")]
    [InlineData("AMAZON.PreviousIntent", "previous")]
    public async Task TrackSkipIntent_ReturnsSilentEndSessionWhenMaSucceeds(
        string intentName,
        string expectedMaCommand)
    {
        string? capturedCommand = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var cmd = doc.RootElement.GetProperty("command").GetString()!;
            if (cmd == "player_queues/get_active_queue")
                return new HttpResponseMessage(HttpStatusCode.BadGateway);

            capturedCommand = cmd;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: intentName, deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal($"players/cmd/{expectedMaCommand}", capturedCommand);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.True(body.GetProperty("shouldEndSession").GetBoolean());
        Assert.False(body.TryGetProperty("outputSpeech", out _));
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(0, 0)]
    public async Task PreviousIntent_UsesPlayIndexToAvoidRestartingCurrentTrackAfterFiveSeconds(
        int currentIndex,
        int expectedTargetIndex)
    {
        string? capturedCommand = null;
        int? capturedIndex = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var cmd = doc.RootElement.GetProperty("command").GetString()!;
            if (cmd == "player_queues/get_active_queue")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        $$$"""{"queue_id":"q-kitchen","current_index":{{{currentIndex}}},"items":10}""",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            capturedCommand = cmd;
            capturedIndex = doc.RootElement.GetProperty("args").GetProperty("index").GetInt32();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Kitchen", "player-kitchen");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.PreviousIntent", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal("player_queues/play_index", capturedCommand);
        Assert.Equal(expectedTargetIndex, capturedIndex);
        Assert.True(invocation.Response!.RootElement.GetProperty("response").GetProperty("shouldEndSession").GetBoolean());
    }

    [Fact]
    public async Task StartOverIntent_UsesCurrentIndexWithMa_FallsBackToPrevious_AndReplaysLocallyWithoutMa()
    {
        var queueAvailable = true;
        var commands = new List<string>();
        int? capturedIndex = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var cmd = doc.RootElement.GetProperty("command").GetString()!;
            commands.Add(cmd);
            if (cmd == "player_queues/get_active_queue")
            {
                return queueAvailable
                    ? new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"queue_id":"q-1","current_index":3,"items":5}""", Encoding.UTF8, "application/json")
                    }
                    : new HttpResponseMessage(HttpStatusCode.BadGateway);
            }

            if (cmd == "player_queues/play_index")
                capturedIndex = doc.RootElement.GetProperty("args").GetProperty("index").GetInt32();

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using (var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler))
        {
            await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

            using var ok = await harness.InvokeAsync(
                AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.StartOverIntent", deviceId: "echo-1"));
            Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
            Assert.Equal(3, capturedIndex);
            Assert.True(ok.Response!.RootElement.GetProperty("response").GetProperty("shouldEndSession").GetBoolean());

            queueAvailable = false;
            using var fallback = await harness.InvokeAsync(
                AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.StartOverIntent", deviceId: "echo-1"));
            Assert.Equal(StatusCodes.Status200OK, fallback.StatusCode);
            Assert.Contains("players/cmd/previous", commands);
        }

        using (var localHarness = await AlexaHandlerHarness.CreateAsync())
        {
            localHarness.PlaybackStore.LatestStream = localHarness.PlaybackStore.LatestStream! with
            {
                OffsetInMilliseconds = 45_000
            };
            using var replay = await localHarness.InvokeAsync(
                AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.StartOverIntent", deviceId: "echo-1"));
            Assert.Equal(StatusCodes.Status200OK, replay.StatusCode);
            var offset = replay.Response!.RootElement
                .GetProperty("response")
                .GetProperty("directives")[0]
                .GetProperty("audioItem")
                .GetProperty("stream")
                .GetProperty("offsetInMilliseconds")
                .GetInt64();
            Assert.Equal(0, offset);
        }
    }

    [Theory]
    [InlineData("PlaybackController.PauseCommandIssued", "players/cmd/pause", "AudioPlayer.Stop")]
    [InlineData("PlaybackController.NextCommandIssued", "players/cmd/next", null)]
    [InlineData("PlaybackController.PreviousCommandIssued", "players/cmd/previous", null)]
    public async Task PlaybackController_HandlesHardwareCommandsWithoutSpeechOrShouldEndSession(
        string requestType,
        string expectedMaCommand,
        string? expectedDirectiveType)
    {
        var maCommands = new List<string>();
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var cmd = doc.RootElement.GetProperty("command").GetString()!;
            if (cmd == "player_queues/get_active_queue")
                return new HttpResponseMessage(HttpStatusCode.BadGateway);

            maCommands.Add(cmd);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(requestType, deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Contains(expectedMaCommand, maCommands);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.TryGetProperty("outputSpeech", out _));
        Assert.False(body.TryGetProperty("shouldEndSession", out _));

        if (expectedDirectiveType is not null)
            Assert.Equal(expectedDirectiveType, body.GetProperty("directives")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task PlaybackControllerPlay_AutoPairsAndResumesWithoutSpeechOrShouldEndSession()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        harness.PlaybackStore.RecordPlayerPush("player-bt");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("PlaybackController.PlayCommandIssued", deviceId: "echo-bt"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal("player-bt", (await harness.DeviceStore.GetDeviceAsync("echo-bt"))?.PlayerId);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.TryGetProperty("outputSpeech", out _));
        Assert.False(body.TryGetProperty("shouldEndSession", out _));
        Assert.Equal("AudioPlayer.Play", body.GetProperty("directives")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task PlaybackControllerPlay_WithEmptyQueue_ReturnsEmptyResponseWithoutSpeechOrShouldEndSession()
    {
        var maHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"queue_id":"q-1","items":0}""", Encoding.UTF8, "application/json")
        });
        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("PlaybackController.PlayCommandIssued", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.TryGetProperty("outputSpeech", out _));
        Assert.False(body.TryGetProperty("shouldEndSession", out _));
        Assert.Empty(body.EnumerateObject());
    }

    [Fact]
    public async Task PlaybackNearlyFinished_EnqueuesNextNonOneShotStreamAndSkipsOneShotOrSameToken()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        harness.PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/next-track.mp3",
            Title: "Next Track",
            Token: "token-2");

        using (var enqueue = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("AudioPlayer.PlaybackNearlyFinished", token: "token-1", deviceId: "echo-1")))
        {
            Assert.Equal(StatusCodes.Status200OK, enqueue.StatusCode);
            var body = enqueue.Response!.RootElement.GetProperty("response");
            Assert.False(body.TryGetProperty("shouldEndSession", out _));
            Assert.False(body.TryGetProperty("outputSpeech", out _));
            var directive = body.GetProperty("directives")[0];
            Assert.Equal("AudioPlayer.Play", directive.GetProperty("type").GetString());
            Assert.Equal("ENQUEUE", directive.GetProperty("playBehavior").GetString());
            var stream = directive.GetProperty("audioItem").GetProperty("stream");
            Assert.Equal("token-2", stream.GetProperty("token").GetString());
            Assert.Equal("token-1", stream.GetProperty("expectedPreviousToken").GetString());
            Assert.Equal(0, stream.GetProperty("offsetInMilliseconds").GetInt64());
        }

        using (var sameToken = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("AudioPlayer.PlaybackNearlyFinished", token: "token-2", deviceId: "echo-1")))
        {
            Assert.Empty(sameToken.Response!.RootElement.GetProperty("response").EnumerateObject());
        }

        harness.PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/flow/stream.mp3",
            Title: "Flow Stream",
            Token: "token-3");

        using var oneShot = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("AudioPlayer.PlaybackNearlyFinished", token: "token-2", deviceId: "echo-1"));
        Assert.Empty(oneShot.Response!.RootElement.GetProperty("response").EnumerateObject());
    }

    [Fact]
    public async Task PlaybackFailed_SetsStoppedStatusAndLogsErrorDetails()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1"))) { }

        using var failed = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(
                "AudioPlayer.PlaybackFailed",
                token: "stream-token",
                deviceId: "echo-1",
                error: new { type = "MEDIA_ERROR_UNKNOWN", message = "Stream timed out" }));

        Assert.Equal(StatusCodes.Status200OK, failed.StatusCode);
        Assert.Equal(DevicePlaybackStatus.Stopped, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
        Assert.Contains(
            harness.LogStore.GetLogs(),
            log => log.RequestType == "AudioPlayer.PlaybackFailed" &&
                log.Result.Contains("MEDIA_ERROR_UNKNOWN") &&
                log.Result.Contains("Stream timed out"));
    }

    [Theory]
    [InlineData("it-IT", "non supporta la riproduzione audio")]
    [InlineData("en-US", "does not support audio playback")]
    public async Task SupportedInterfaces_WithoutAudioPlayer_ReturnsLocalizedSpeech(
        string locale,
        string expectedSnippet)
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var interfaces = new Dictionary<string, object>();

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(
                "LaunchRequest",
                deviceId: "echo-no-audio",
                locale: locale,
                supportedInterfaces: interfaces));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.TryGetProperty("directives", out _));
        Assert.Contains(expectedSnippet, body.GetProperty("outputSpeech").GetProperty("text").GetString());
    }

    [Fact]
    public async Task SupportedInterfaces_WithAudioPlayer_ReturnsPlayDirective()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var interfaces = new Dictionary<string, object> { ["AudioPlayer"] = new { } };

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(
                "LaunchRequest",
                deviceId: "echo-audio",
                supportedInterfaces: interfaces));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal(
            "AudioPlayer.Play",
            invocation.Response!.RootElement.GetProperty("response").GetProperty("directives")[0].GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("AMAZON.LoopOnIntent", "player_queues/repeat", "repeat_mode", "all")]
    [InlineData("AMAZON.LoopOffIntent", "player_queues/repeat", "repeat_mode", "off")]
    [InlineData("AMAZON.ShuffleOnIntent", "player_queues/shuffle", "shuffle_enabled", "true")]
    [InlineData("AMAZON.ShuffleOffIntent", "player_queues/shuffle", "shuffle_enabled", "false")]
    public async Task QueueModeIntents_ForwardRepeatAndShuffleToMusicAssistant(
        string intentName,
        string expectedCommand,
        string expectedArgName,
        string expectedValue)
    {
        string? capturedCommand = null;
        string? capturedArgValue = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var cmd = doc.RootElement.GetProperty("command").GetString()!;
            if (cmd == "player_queues/get_active_queue")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"queue_id":"q-1","items":4}""", Encoding.UTF8, "application/json")
                };
            }

            capturedCommand = cmd;
            var prop = doc.RootElement.GetProperty("args").GetProperty(expectedArgName);
            capturedArgValue = prop.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => prop.GetString()
            };
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: intentName, deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal(expectedCommand, capturedCommand);
        Assert.Equal(expectedValue, capturedArgValue);
        Assert.True(invocation.Response!.RootElement.GetProperty("response").GetProperty("shouldEndSession").GetBoolean());
        Assert.False(invocation.Response.RootElement.GetProperty("response").TryGetProperty("outputSpeech", out _));
    }

    [Fact]
    public async Task QueueModeIntent_ReturnsFallbackSpeechWhenUnconfiguredOrEmptyQueue()
    {
        using (var unconfigured = await AlexaHandlerHarness.CreateAsync())
        {
            using var res = await unconfigured.InvokeAsync(
                AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ShuffleOnIntent", deviceId: "echo-1"));
            Assert.Contains(
                "can't control",
                res.Response!.RootElement.GetProperty("response").GetProperty("outputSpeech").GetProperty("text").GetString(),
                StringComparison.OrdinalIgnoreCase);
        }

        var emptyHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"queue_id":"q-1","items":0}""", Encoding.UTF8, "application/json")
        });
        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: emptyHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");
        using var emptyRes = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.LoopOnIntent", deviceId: "echo-1"));
        Assert.Contains(
            "no active audio stream",
            emptyRes.Response!.RootElement.GetProperty("response").GetProperty("outputSpeech").GetProperty("text").GetString(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NextIntent_ReturnsErrorSpeechWhenMaCommandFails()
    {
        var maHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using var harness = await AlexaHandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.NextIntent", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var text = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("outputSpeech")
            .GetProperty("text")
            .GetString();
        Assert.Contains("can't control", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HelpIntent_ReturnsSpeechWithoutEndingSession()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.HelpIntent"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.GetProperty("shouldEndSession").GetBoolean());
        Assert.Contains("pause, resume", body.GetProperty("outputSpeech").GetProperty("text").GetString());
    }

    [Fact]
    public async Task UnknownIntent_ReturnsFallbackSpeechAndLogsUnhandledIntent()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "RandomCustomIntent", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.GetProperty("shouldEndSession").GetBoolean());
        Assert.Contains("didn't understand", body.GetProperty("outputSpeech").GetProperty("text").GetString());

        var log = Assert.Single(harness.LogStore.GetLogs());
        Assert.Equal("IntentRequest", log.RequestType);
        Assert.Equal("RandomCustomIntent", log.IntentName);
        Assert.Equal("Unhandled intent", log.Result);
    }

    [Fact]
    public async Task PlaybackFinished_UpdatesDeviceStatusToFinished()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1"))) { }

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("AudioPlayer.PlaybackFinished", token: "stream-token", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal(DevicePlaybackStatus.Finished, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
    }

    [Fact]
    public async Task ResumeIntent_UsesOffsetFromPlaybackStoppedEvent()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        using (var launch = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-1")))
            Assert.Equal(StatusCodes.Status200OK, launch.StatusCode);

        using (var stopped = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(
                "AudioPlayer.PlaybackStopped",
                token: "stream-token",
                offsetInMilliseconds: 12345,
                deviceId: "echo-1")))
        {
            Assert.Equal(StatusCodes.Status200OK, stopped.StatusCode);
        }

        Assert.Equal(DevicePlaybackStatus.Stopped, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
        Assert.Equal(12345, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Stream.OffsetInMilliseconds);

        using var resumed = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent"));

        Assert.Equal(StatusCodes.Status200OK, resumed.StatusCode);
        var offset = resumed.Response!.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("audioItem")
            .GetProperty("stream")
            .GetProperty("offsetInMilliseconds")
            .GetInt64();
        Assert.Equal(12345, offset);
    }

    [Fact]
    public async Task ResumeIntent_PreservesOffsetLargerThanAlexaNetModelRange()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var offset = (long)int.MaxValue + 1;
        harness.PlaybackStore.LatestStream = harness.PlaybackStore.LatestStream! with
        {
            OffsetInMilliseconds = offset
        };

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var actualOffset = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("audioItem")
            .GetProperty("stream")
            .GetProperty("offsetInMilliseconds")
            .GetInt64();
        Assert.Equal(offset, actualOffset);
    }

    [Fact]
    public async Task PauseStopAndResumeIntents_SuppressSingleEchoedCommandWithinWindow()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 18, 0, 0, TimeSpan.Zero));
        var maCommands = new List<string>();
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: new StubHttpMessageHandler(async (req, ct) =>
            {
                var payload = await req.Content!.ReadAsStringAsync(ct);
                using var json = JsonDocument.Parse(payload);
                maCommands.Add(json.RootElement.GetProperty("command").GetString()!);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            timeProvider: clock);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Kitchen Echo", "player-kitchen");

        using (var firstPause = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, firstPause.StatusCode);
        }

        Assert.Equal(["players/cmd/pause"], maCommands);
        Assert.Equal("it-IT", (await harness.DeviceStore.GetDeviceAsync("echo-1"))?.Locale);

        clock.Advance(TimeSpan.FromSeconds(3));
        using (var echoedStop = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.StopIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, echoedStop.StatusCode);
        }

        Assert.Equal(["players/cmd/pause"], maCommands);

        using (var genuineSecondPause = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, genuineSecondPause.StatusCode);
        }

        Assert.Equal(["players/cmd/pause", "players/cmd/pause"], maCommands);

        clock.Advance(TimeSpan.FromSeconds(9));
        using (var pauseAfterWindow = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, pauseAfterWindow.StatusCode);
        }

        Assert.Equal(["players/cmd/pause", "players/cmd/pause", "players/cmd/pause"], maCommands);
    }

    [Fact]
    public async Task ResumeIntent_ResumesActiveMusicAssistantQueueAfterResponse_AndCancelsWhenSupersededByPause()
    {
        var maCommands = new ConcurrentQueue<string>();
        var resumedQueueId = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeCalls = 0;
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: new StubHttpMessageHandler(async (req, ct) =>
            {
                var payload = await req.Content!.ReadAsStringAsync(ct);
                using var json = JsonDocument.Parse(payload);
                var command = json.RootElement.GetProperty("command").GetString()!;
                maCommands.Enqueue(command);

                if (command == "player_queues/get_active_queue")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"queue_id":"queue-kitchen","items":3}""",
                            Encoding.UTF8,
                            "application/json")
                    };
                }

                if (command == "player_queues/resume")
                {
                    Interlocked.Increment(ref resumeCalls);
                    var queueId = json.RootElement.GetProperty("args").GetProperty("queue_id").GetString()!;
                    resumedQueueId.TrySetResult(queueId);
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }));

        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Kitchen Echo", "player-kitchen");

        using (var firstResume = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, firstResume.StatusCode);
            var body = firstResume.Response!.RootElement.GetProperty("response");
            Assert.True(body.GetProperty("shouldEndSession").GetBoolean());
            Assert.False(body.TryGetProperty("directives", out _));
        }

        Assert.Equal(["player_queues/get_active_queue"], maCommands.ToArray());
        Assert.Contains(harness.LogStore.GetLogs(), log => log.Result == "MA queue resume");

        Assert.Equal("queue-kitchen", await resumedQueueId.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(1, Volatile.Read(ref resumeCalls));

        using (var secondResume = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, secondResume.StatusCode);
        }

        using (var pause = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, pause.StatusCode);
        }

        await Task.Delay(250);
        Assert.Equal(1, Volatile.Read(ref resumeCalls));
        Assert.Contains("players/cmd/pause", maCommands);
    }

    [Fact]
    public async Task ResumeIntent_HandlesEmptyQueueSpeech_AndFallsBackToStoredOneShotStreamWithZeroOffsetWhenMaUnreachable()
    {
        var returnUnreachable = false;
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: new StubHttpMessageHandler(_ =>
                returnUnreachable
                    ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                    : new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"queue_id":"queue-kitchen","items":0}""",
                            Encoding.UTF8,
                            "application/json")
                    }));

        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Kitchen Echo", "player-kitchen");
        harness.PlaybackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto(
                "https://flow.example.test/flow/old.mp3",
                Title: "Old Track",
                PlayerId: "player-kitchen",
                Token: "tok-old",
                OffsetInMilliseconds: 15000),
            DevicePlaybackStatus.Stopped);

        using (var emptyQueue = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, emptyQueue.StatusCode);
            var text = emptyQueue.Response!.RootElement
                .GetProperty("response")
                .GetProperty("outputSpeech")
                .GetProperty("text")
                .GetString();
            Assert.Contains("Non c'è alcuno stream", text);
        }

        returnUnreachable = true;
        using (var fallbackResume = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, fallbackResume.StatusCode);
            var stream = fallbackResume.Response!.RootElement
                .GetProperty("response")
                .GetProperty("directives")[0]
                .GetProperty("audioItem")
                .GetProperty("stream");
            Assert.Equal("https://flow.example.test/flow/old.mp3", stream.GetProperty("url").GetString());
            Assert.Equal(0, stream.GetProperty("offsetInMilliseconds").GetInt64());
        }
    }

    [Theory]
    [InlineData("invalid", StatusCodes.Status400BadRequest)]
    [InlineData("wrong-skill", StatusCodes.Status401Unauthorized)]
    public async Task InvalidOrUnauthorizedRequest_ReturnsExpectedStatus(string mode, int expectedStatus)
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var body = mode == "invalid"
            ? "{ invalid json"
            : AlexaHandlerHarness.Request("LaunchRequest", skillId: "another-skill");

        using var invocation = await harness.InvokeAsync(body);

        Assert.Equal(expectedStatus, invocation.StatusCode);
    }

    [Fact]
    public async Task UnknownRequestType_IsAcknowledged()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("NewAlexaRequest"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal(
            JsonValueKind.Object,
            invocation.Response!.RootElement.GetProperty("response").ValueKind);
        Assert.Empty(invocation.Response.RootElement.GetProperty("response").EnumerateObject());
    }

    [Fact]
    public async Task MissingSkillId_DisablesAlexaEndpointWithServiceUnavailable()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync(skillId: "");

        using var invocation = await harness.InvokeAsync("{}");

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, invocation.StatusCode);
    }

    [Fact]
    public async Task OversizedRequest_IsRejectedBeforeParsing()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var context = harness.CreateContext();
        context.Request.ContentLength = 256 * 1024 + 1;

        var result = await harness.Handler.HandleAsync(context.Request);
        await result.ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("it-IT", "Puoi dire pausa, riprendi")]
    [InlineData("de-DE", "Du kannst Pause, Weiter")]
    [InlineData("fr-FR", "Vous pouvez dire pause")]
    [InlineData("es-ES", "Puedes decir pausa")]
    [InlineData("nl-NL", "Je kunt pauze, hervatten")]
    [InlineData("ja-JP", "You can say pause, resume")]
    public async Task HelpIntent_RespondsInAlexaRequestLocale(string locale, string expectedSnippet)
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.HelpIntent", locale: locale));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var text = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("outputSpeech")
            .GetProperty("text")
            .GetString();
        Assert.Contains(expectedSnippet, text);
    }

    [Fact]
    public async Task LaunchRequest_UsesDedicatedPlayerStreamForEachMappedEcho()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        await harness.DeviceStore.UpsertDeviceAsync("echo-kitchen", "Kitchen", "player-kitchen");
        await harness.DeviceStore.UpsertDeviceAsync("echo-living", "Living", "player-living");

        var devices = await harness.DeviceStore.GetAllDevicesAsync();
        var kitchenStream = new StreamPayloadDto(
            "https://media.example.test/kitchen.mp3",
            Title: "Kitchen Song",
            PlayerId: "player-kitchen",
            UpdatedAtUtc: new DateTime(2026, 12, 18, 19, 0, 0, DateTimeKind.Utc),
            Token: "tok-kitchen");
        var livingStream = new StreamPayloadDto(
            "https://media.example.test/living.mp3",
            Title: "Living Song",
            PlayerId: "player-living",
            UpdatedAtUtc: new DateTime(2026, 12, 18, 19, 0, 1, DateTimeKind.Utc),
            Token: "tok-living");

        harness.PlaybackStore.LatestStream = kitchenStream;
        harness.PlaybackStore.UpdateDevicePlaybackForPlayer(kitchenStream, devices);
        harness.PlaybackStore.LatestStream = livingStream;
        harness.PlaybackStore.UpdateDevicePlaybackForPlayer(livingStream, devices);

        using (var kitchen = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-kitchen")))
        {
            Assert.Equal(StatusCodes.Status200OK, kitchen.StatusCode);
            var streamUrl = kitchen.Response!.RootElement
                .GetProperty("response").GetProperty("directives")[0]
                .GetProperty("audioItem").GetProperty("stream").GetProperty("url").GetString();
            Assert.Equal("https://media.example.test/kitchen.mp3", streamUrl);
        }

        using (var living = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-living")))
        {
            Assert.Equal(StatusCodes.Status200OK, living.StatusCode);
            var streamUrl = living.Response!.RootElement
                .GetProperty("response").GetProperty("directives")[0]
                .GetProperty("audioItem").GetProperty("stream").GetProperty("url").GetString();
            Assert.Equal("https://media.example.test/living.mp3", streamUrl);
        }
    }

    [Fact]
    public async Task ResumeIntent_ResumesEachEchoOwnStreamAndOffsetIndependently()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        var kitchenStream = new StreamPayloadDto(
            "https://media.example.test/kitchen.mp3",
            Title: "Kitchen Song",
            Token: "tok-kitchen",
            OffsetInMilliseconds: 42_000);
        harness.PlaybackStore.TrackDevicePlayback("echo-kitchen", kitchenStream, DevicePlaybackStatus.Paused);

        harness.PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/living.mp3",
            Title: "Living Song",
            Token: "tok-living",
            OffsetInMilliseconds: 5_000);

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-kitchen"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var stream = invocation.Response!.RootElement
            .GetProperty("response").GetProperty("directives")[0]
            .GetProperty("audioItem").GetProperty("stream");
        Assert.Equal("https://media.example.test/kitchen.mp3", stream.GetProperty("url").GetString());
        Assert.Equal(42_000, stream.GetProperty("offsetInMilliseconds").GetInt64());
    }

    [Fact]
    public async Task LaunchRequest_PrefersNewerGlobalStreamWhenPushHasNoPlayerId()
    {
        using var harness = await AlexaHandlerHarness.CreateAsync();
        await harness.DeviceStore.UpsertDeviceAsync("echo-kitchen", "Kitchen", "player-kitchen");
        var devices = await harness.DeviceStore.GetAllDevicesAsync();

        var olderPlayerStream = new StreamPayloadDto(
            "https://media.example.test/old-kitchen.mp3",
            Title: "Old Song",
            PlayerId: "player-kitchen",
            UpdatedAtUtc: new DateTime(2026, 12, 18, 19, 0, 0, DateTimeKind.Utc),
            Token: "tok-old");
        harness.PlaybackStore.LatestStream = olderPlayerStream;
        harness.PlaybackStore.UpdateDevicePlaybackForPlayer(olderPlayerStream, devices);

        harness.PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/newer-global.mp3",
            Title: "New Global Song",
            PlayerId: null,
            UpdatedAtUtc: new DateTime(2026, 12, 18, 19, 1, 0, DateTimeKind.Utc),
            Token: "tok-new");

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-kitchen"));
        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var streamUrl = invocation.Response!.RootElement
            .GetProperty("response").GetProperty("directives")[0]
            .GetProperty("audioItem").GetProperty("stream").GetProperty("url").GetString();
        Assert.Equal("https://media.example.test/newer-global.mp3", streamUrl);
    }

    [Theory]
    [InlineData("LaunchRequest", null)]
    [InlineData("IntentRequest", "PlayMusicIntent")]
    [InlineData("IntentRequest", "PlayAudio")]
    public async Task AutoPair_LinksUnmappedEchoWithoutMusicAssistantApi(string requestType, string? intentName)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        using var harness = await AlexaHandlerHarness.CreateAsync(timeProvider: clock);
        harness.PlaybackStore.RecordPlayerPush("player-kitchen");

        using var invocation = await harness.InvokeAsync(
            AlexaHandlerHarness.Request(requestType, intentName: intentName, deviceId: "echo-new"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var device = await harness.DeviceStore.GetDeviceAsync("echo-new");
        Assert.NotNull(device);
        Assert.Equal("player-kitchen", device.PlayerId);
        Assert.Equal("New Echo", device.FriendlyName);
        Assert.Contains(harness.LogStore.GetLogs(), log => log.RequestType == "AutoPair");
    }

    [Fact]
    public async Task AutoPair_RenamesDefaultEchoFromMusicAssistantPlayers()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var maHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """[{"player_id":"player-kitchen","name":"Echo Dot Cucina"}]""",
                Encoding.UTF8,
                "application/json")
        });
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: maHandler,
            timeProvider: clock);
        harness.PlaybackStore.RecordPlayerPush("player-kitchen");

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-new"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var device = await harness.DeviceStore.GetDeviceAsync("echo-new");
        Assert.Equal("player-kitchen", device?.PlayerId);
        Assert.Equal("Echo Dot Cucina", device?.FriendlyName);
    }

    [Fact]
    public async Task AutoPair_PreservesCustomFriendlyNameWhenLinking()
    {
        var maCalls = 0;
        var maHandler = new StubHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref maCalls);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[{"player_id":"player-kitchen","name":"Echo Dot Cucina"}]""",
                    Encoding.UTF8,
                    "application/json")
            };
        });
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-custom", "Taverna", "");
        harness.PlaybackStore.RecordPlayerPush("player-kitchen");

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-custom"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var device = await harness.DeviceStore.GetDeviceAsync("echo-custom");
        Assert.Equal("player-kitchen", device?.PlayerId);
        Assert.Equal("Taverna", device?.FriendlyName);
        Assert.Equal(0, maCalls);
    }

    [Fact]
    public async Task AutoPair_FallsBackToDefaultNameWhenRenameLookupTimesOut()
    {
        var maHandler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var harness = await AlexaHandlerHarness.CreateAsync(
            maApiUrl: "http://ma.local:8095",
            maHandler: maHandler);
        harness.PlaybackStore.RecordPlayerPush("player-slow");

        using var invocation = await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-slow"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var device = await harness.DeviceStore.GetDeviceAsync("echo-slow");
        Assert.Equal("player-slow", device?.PlayerId);
        Assert.Equal("New Echo", device?.FriendlyName);
    }

    [Fact]
    public async Task AutoPair_SkipsWhenAmbiguousAlreadyAssignedOrExpired()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        using var harness = await AlexaHandlerHarness.CreateAsync(timeProvider: clock);
        await harness.DeviceStore.UpsertDeviceAsync("echo-existing", "Living", "player-living");

        harness.PlaybackStore.RecordPlayerPush("player-a");
        harness.PlaybackStore.RecordPlayerPush("player-b");
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-ambiguous"))) { }
        Assert.Equal("", (await harness.DeviceStore.GetDeviceAsync("echo-ambiguous"))?.PlayerId);

        clock.Advance(TimeSpan.FromSeconds(13));
        harness.PlaybackStore.RecordPlayerPush("player-living");
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-assigned"))) { }
        Assert.Equal("", (await harness.DeviceStore.GetDeviceAsync("echo-assigned"))?.PlayerId);

        clock.Advance(TimeSpan.FromSeconds(13));
        harness.PlaybackStore.RecordPlayerPush("player-expired");
        clock.Advance(TimeSpan.FromSeconds(13));
        using (await harness.InvokeAsync(AlexaHandlerHarness.Request("LaunchRequest", deviceId: "echo-expired"))) { }
        Assert.Equal("", (await harness.DeviceStore.GetDeviceAsync("echo-expired"))?.PlayerId);
    }
}
