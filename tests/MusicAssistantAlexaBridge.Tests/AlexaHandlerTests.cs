using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class AlexaHandlerTests
{
    private const string SkillId = "amzn1.ask.skill.test";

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
        using var harness = await HandlerHarness.CreateAsync();

        using (var invocation = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-1")))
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
        Assert.Equal("Starting", playback?.Status);
        Assert.Equal("Test track", playback?.Stream.Title);
        Assert.Equal("Test artist", playback?.Stream.Artist);
        Assert.Equal("https://media.example.test/art.jpg", playback?.Stream.ImageUrl);

        using var started = await harness.InvokeAsync(
            Request("AudioPlayer.PlaybackStarted", token: "stream-token", deviceId: "echo-1"));
        Assert.Equal(StatusCodes.Status200OK, started.StatusCode);
        Assert.Equal("Playing", harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
    }

    [Fact]
    public async Task LaunchRequest_WithoutActiveStream_ReturnsSpeech()
    {
        using var harness = await HandlerHarness.CreateAsync();
        harness.PlaybackStore.LatestStream = null;

        using var invocation = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-1"));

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
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: intentName));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var directiveType = invocation.Response!.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("type")
            .GetString();
        Assert.Equal("AudioPlayer.Play", directiveType);
    }

    [Theory]
    [InlineData("AMAZON.PauseIntent", "pause", "Paused")]
    [InlineData("AMAZON.StopIntent", "stop", "Stopped")]
    [InlineData("AMAZON.CancelIntent", "stop", "Stopped")]
    public async Task StopOrPauseIntent_ForwardsCommandAndReturnsAudioPlayerStop(
        string intentName,
        string expectedMaCommand,
        string expectedPlaybackStatus)
    {
        string? capturedCommand = null;
        var maHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            capturedCommand = doc.RootElement.GetProperty("command").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await HandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");
        using (await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-1"))) { }

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: intentName, deviceId: "echo-1"));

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
            capturedCommand = doc.RootElement.GetProperty("command").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var harness = await HandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: intentName, deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal($"players/cmd/{expectedMaCommand}", capturedCommand);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.True(body.GetProperty("shouldEndSession").GetBoolean());
        Assert.False(body.TryGetProperty("outputSpeech", out _));
    }

    [Fact]
    public async Task NextIntent_ReturnsErrorSpeechWhenMaCommandFails()
    {
        var maHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using var harness = await HandlerHarness.CreateAsync(maApiUrl: "http://ma.local:8095", maHandler: maHandler);
        await harness.DeviceStore.UpsertDeviceAsync("echo-1", "Echo", "player-1");

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.NextIntent", deviceId: "echo-1"));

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
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.HelpIntent"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var body = invocation.Response!.RootElement.GetProperty("response");
        Assert.False(body.GetProperty("shouldEndSession").GetBoolean());
        Assert.Contains("pause, resume", body.GetProperty("outputSpeech").GetProperty("text").GetString());
    }

    [Fact]
    public async Task UnknownIntent_ReturnsFallbackSpeechAndLogsUnhandledIntent()
    {
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "RandomCustomIntent", deviceId: "echo-1"));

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
        using var harness = await HandlerHarness.CreateAsync();
        using (await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-1"))) { }

        using var invocation = await harness.InvokeAsync(
            Request("AudioPlayer.PlaybackFinished", token: "stream-token", deviceId: "echo-1"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal("Finished", harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
    }

    [Fact]
    public async Task ResumeIntent_UsesOffsetFromPlaybackStoppedEvent()
    {
        using var harness = await HandlerHarness.CreateAsync();
        using (var launch = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-1")))
            Assert.Equal(StatusCodes.Status200OK, launch.StatusCode);

        using (var stopped = await harness.InvokeAsync(
            Request(
                "AudioPlayer.PlaybackStopped",
                token: "stream-token",
                offsetInMilliseconds: 12345,
                deviceId: "echo-1")))
        {
            Assert.Equal(StatusCodes.Status200OK, stopped.StatusCode);
        }

        Assert.Equal("Stopped", harness.PlaybackStore.GetDevicePlayback("echo-1")?.Status);
        Assert.Equal(12345, harness.PlaybackStore.GetDevicePlayback("echo-1")?.Stream.OffsetInMilliseconds);

        using var resumed = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent"));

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
        using var harness = await HandlerHarness.CreateAsync();
        var offset = (long)int.MaxValue + 1;
        harness.PlaybackStore.LatestStream = harness.PlaybackStore.LatestStream! with
        {
            OffsetInMilliseconds = offset
        };

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent"));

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
        using var harness = await HandlerHarness.CreateAsync(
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
            Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, firstPause.StatusCode);
        }

        Assert.Equal(["players/cmd/pause"], maCommands);
        Assert.Equal("it-IT", (await harness.DeviceStore.GetDeviceAsync("echo-1"))?.Locale);

        clock.Advance(TimeSpan.FromSeconds(3));
        using (var echoedStop = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.StopIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, echoedStop.StatusCode);
        }

        Assert.Equal(["players/cmd/pause"], maCommands);

        using (var genuineSecondPause = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, genuineSecondPause.StatusCode);
        }

        Assert.Equal(["players/cmd/pause", "players/cmd/pause"], maCommands);

        clock.Advance(TimeSpan.FromSeconds(9));
        using (var pauseAfterWindow = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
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
        using var harness = await HandlerHarness.CreateAsync(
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
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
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
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
        {
            Assert.Equal(StatusCodes.Status200OK, secondResume.StatusCode);
        }

        using (var pause = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.PauseIntent", deviceId: "echo-1", locale: "it-IT")))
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
        using var harness = await HandlerHarness.CreateAsync(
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
            "Stopped");

        using (var emptyQueue = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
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
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-1", locale: "it-IT")))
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

    [Fact]
    public async Task RequestWithDifferentSkillId_IsUnauthorized()
    {
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(Request("LaunchRequest", skillId: "another-skill"));

        Assert.Equal(StatusCodes.Status401Unauthorized, invocation.StatusCode);
    }

    [Fact]
    public async Task UnknownRequestType_IsAcknowledged()
    {
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(Request("NewAlexaRequest"));

        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        Assert.Equal(
            JsonValueKind.Object,
            invocation.Response!.RootElement.GetProperty("response").ValueKind);
        Assert.Empty(invocation.Response.RootElement.GetProperty("response").EnumerateObject());
    }

    [Fact]
    public async Task InvalidJson_ReturnsBadRequest()
    {
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync("{ invalid json");

        Assert.Equal(StatusCodes.Status400BadRequest, invocation.StatusCode);
    }

    [Fact]
    public async Task MissingSkillId_DisablesAlexaEndpointWithServiceUnavailable()
    {
        using var harness = await HandlerHarness.CreateAsync(skillId: "");

        using var invocation = await harness.InvokeAsync("{}");

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, invocation.StatusCode);
    }

    [Fact]
    public async Task OversizedRequest_IsRejectedBeforeParsing()
    {
        using var harness = await HandlerHarness.CreateAsync();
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
        using var harness = await HandlerHarness.CreateAsync();

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.HelpIntent", locale: locale));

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
        using var harness = await HandlerHarness.CreateAsync();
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

        using (var kitchen = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-kitchen")))
        {
            Assert.Equal(StatusCodes.Status200OK, kitchen.StatusCode);
            var streamUrl = kitchen.Response!.RootElement
                .GetProperty("response").GetProperty("directives")[0]
                .GetProperty("audioItem").GetProperty("stream").GetProperty("url").GetString();
            Assert.Equal("https://media.example.test/kitchen.mp3", streamUrl);
        }

        using (var living = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-living")))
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
        using var harness = await HandlerHarness.CreateAsync();
        var kitchenStream = new StreamPayloadDto(
            "https://media.example.test/kitchen.mp3",
            Title: "Kitchen Song",
            Token: "tok-kitchen",
            OffsetInMilliseconds: 42_000);
        harness.PlaybackStore.TrackDevicePlayback("echo-kitchen", kitchenStream, "Paused");

        harness.PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/living.mp3",
            Title: "Living Song",
            Token: "tok-living",
            OffsetInMilliseconds: 5_000);

        using var invocation = await harness.InvokeAsync(
            Request("IntentRequest", intentName: "AMAZON.ResumeIntent", deviceId: "echo-kitchen"));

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
        using var harness = await HandlerHarness.CreateAsync();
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

        using var invocation = await harness.InvokeAsync(Request("LaunchRequest", deviceId: "echo-kitchen"));
        Assert.Equal(StatusCodes.Status200OK, invocation.StatusCode);
        var streamUrl = invocation.Response!.RootElement
            .GetProperty("response").GetProperty("directives")[0]
            .GetProperty("audioItem").GetProperty("stream").GetProperty("url").GetString();
        Assert.Equal("https://media.example.test/newer-global.mp3", streamUrl);
    }

    private static string Request(
        string type,
        string? skillId = null,
        string? intentName = null,
        string? token = null,
        long? offsetInMilliseconds = null,
        string? deviceId = null,
        string? locale = null)
    {
        var request = new Dictionary<string, object?> { ["type"] = type };
        if (intentName is not null) request["intent"] = new { name = intentName };
        if (token is not null) request["token"] = token;
        if (offsetInMilliseconds is not null) request["offsetInMilliseconds"] = offsetInMilliseconds;
        if (locale is not null) request["locale"] = locale;
        return JsonSerializer.Serialize(new
        {
            context = new
            {
                System = new
                {
                    application = new { applicationId = skillId ?? SkillId },
                    device = deviceId is null ? null : new { deviceId }
                }
            },
            request
        });
    }

    private sealed class HandlerHarness : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32 });
        private readonly ServiceProvider _services = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .Configure<JsonOptions>(_ => { })
            .BuildServiceProvider();

        private HandlerHarness(
            string skillId,
            string maApiUrl,
            HttpMessageHandler? maHandler,
            TimeProvider? timeProvider)
        {
            var clock = timeProvider ?? TimeProvider.System;
            _httpClient = maHandler is null ? new HttpClient() : new HttpClient(maHandler);
            if (!string.IsNullOrWhiteSpace(maApiUrl))
                _httpClient.BaseAddress = new Uri($"{maApiUrl}/");

            var config = new BridgeOptions
            {
                Alexa = new()
                {
                    SkillId = skillId,
                    VerifySignature = false
                },
                Authentication = new()
                {
                    Username = "test",
                    Password = "temporary-test-password"
                },
                MusicAssistant = new()
                {
                    ApiUrl = maApiUrl
                }
            };
            var options = Options.Create(config);
            DeviceStore = new InMemoryDeviceStore(clock);
            PlaybackStore = new InMemoryPlaybackStateStore(clock);
            LogStore = new InMemoryInvocationLogStore(clock);
            PlaybackStore.LatestStream = new StreamPayloadDto(
                "https://media.example.test/track.mp3",
                Title: "Test track",
                Artist: "Test artist",
                ImageUrl: "https://media.example.test/art.jpg",
                Token: "stream-token");
            var maClient = new MusicAssistantClient(
                _httpClient,
                options,
                NullLogger<MusicAssistantClient>.Instance);
            Handler = new AlexaHandler(
                options,
                DeviceStore,
                PlaybackStore,
                LogStore,
                maClient,
                new AlexaSignatureVerifier(
                    new AlexaCertificateClient(_httpClient, _cache, clock),
                    clock,
                    NullLogger<AlexaSignatureVerifier>.Instance),
                new AlexaSpeechLocalizer(),
                clock);
        }

        public static Task<HandlerHarness> CreateAsync(
            string skillId = SkillId,
            string maApiUrl = "",
            HttpMessageHandler? maHandler = null,
            TimeProvider? timeProvider = null) =>
            Task.FromResult(new HandlerHarness(skillId, maApiUrl, maHandler, timeProvider));

        public InMemoryDeviceStore DeviceStore { get; }
        public InMemoryPlaybackStateStore PlaybackStore { get; }
        public InMemoryInvocationLogStore LogStore { get; }
        public AlexaHandler Handler { get; }

        public DefaultHttpContext CreateContext() => new() { RequestServices = _services };

        public async Task<InvocationResponse> InvokeAsync(string body)
        {
            var context = CreateContext();
            var requestBytes = Encoding.UTF8.GetBytes(body);
            context.Request.Body = new MemoryStream(requestBytes);
            context.Request.ContentLength = requestBytes.Length;
            context.Response.Body = new MemoryStream();

            var result = await Handler.HandleAsync(context.Request);
            await result.ExecuteAsync(context);

            if (context.Response.Body.Length == 0)
                return new InvocationResponse(context.Response.StatusCode, null);

            context.Response.Body.Position = 0;
            return new InvocationResponse(context.Response.StatusCode, await JsonDocument.ParseAsync(context.Response.Body));
        }

        public void Dispose()
        {
            _cache.Dispose();
            _httpClient.Dispose();
            _services.Dispose();
        }
    }

    private sealed record InvocationResponse(int StatusCode, JsonDocument? Response) : IDisposable
    {
        public void Dispose() => Response?.Dispose();
    }
}
