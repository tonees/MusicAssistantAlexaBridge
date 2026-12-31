using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Endpoints;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class AlexaEndpointsTests
{
    [Fact]
    public void GetLatestUrl_Returns404WhenNoStream_And200WhenStreamExists()
    {
        var playbackStore = new InMemoryPlaybackStateStore();

        var notFound = Assert.IsType<ProblemHttpResult>(AlexaEndpoints.GetLatestUrl(playbackStore).Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);

        playbackStore.LatestStream = new StreamPayloadDto("https://media.example.test/track.mp3", Title: "Song");
        var ok = Assert.IsType<Ok<StreamPayloadDto>>(AlexaEndpoints.GetLatestUrl(playbackStore).Result);
        Assert.Equal("Song", ok.Value?.Title);
    }

    [Fact]
    public async Task GetIntents_DefaultsToEnglish_AndAutoResolvesLastDeviceLocale()
    {
        var deviceStore = new InMemoryDeviceStore();
        var localizer = new AlexaSpeechLocalizer();

        var defaultOk = await AlexaEndpoints.GetIntents(null, deviceStore, localizer, CancellationToken.None);
        Assert.Equal("en-US", defaultOk.Value?.Locale);
        Assert.Equal("", defaultOk.Value?.InvocationName);
        Assert.Equal(6, defaultOk.Value?.Intents.Count);
        Assert.Contains(defaultOk.Value!.Intents, i => i.Intent == "AMAZON.PauseIntent" && i.Utterances.Contains("pause"));

        await deviceStore.TouchDeviceAsync("echo-it", "it-IT");
        var italianOk = await AlexaEndpoints.GetIntents(null, deviceStore, localizer, CancellationToken.None);
        Assert.Equal("it-IT", italianOk.Value?.Locale);
        Assert.Equal("", italianOk.Value?.InvocationName);
        Assert.Contains(italianOk.Value!.Intents, i => i.Intent == "AMAZON.PauseIntent" && i.Utterances[0] == "metti in pausa");
        Assert.Contains(italianOk.Value!.Intents, i => i.Intent == "AMAZON.ResumeIntent" && i.Utterances[0] == "riprendi");

        var explicitDutch = await AlexaEndpoints.GetIntents("nl-NL", deviceStore, localizer, CancellationToken.None);
        Assert.Equal("nl-NL", explicitDutch.Value?.Locale);
        Assert.Equal("", explicitDutch.Value?.InvocationName);
        Assert.Contains(explicitDutch.Value!.Intents, i => i.Intent == "AMAZON.PauseIntent" && i.Utterances[0] == "pauze");
    }

    [Fact]
    public async Task PostIntent_Returns503WhenHomeAssistantNotConfigured()
    {
        using var http = new HttpClient();
        var haClient = CreateHomeAssistantClient(http, haConfigured: false);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("pause", "media_player.echo"),
            haClient,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
    }

    [Fact]
    public async Task PostIntent_Returns400ForUnsupportedCommand()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var haClient = CreateHomeAssistantClient(http, haConfigured: true);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("unknown_cmd", "media_player.echo"),
            haClient,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task PostIntent_Returns400ForInvalidPlayerId()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var haClient = CreateHomeAssistantClient(http, haConfigured: true);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("pause", "light.living_room"),
            haClient,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task PostIntent_Returns400WhenVolumeSetMissingLevel()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var haClient = CreateHomeAssistantClient(http, haConfigured: true);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("volume_set", "media_player.echo", VolumeLevel: null),
            haClient,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task PostIntent_Returns200WhenHomeAssistantSucceeds()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var haClient = CreateHomeAssistantClient(http, haConfigured: true);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("volume_set", "media_player.echo", VolumeLevel: 0.5),
            haClient,
            CancellationToken.None);

        var ok = Assert.IsType<Ok<StatusResponseDto>>(result.Result);
        Assert.Equal("ok", ok.Value?.Status);
    }

    [Fact]
    public async Task PostIntent_Returns502WhenHomeAssistantFails()
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var haClient = CreateHomeAssistantClient(http, haConfigured: true);

        var result = await AlexaEndpoints.PostIntent(
            new AlexaIntentCommandDto("pause", "media_player.echo"),
            haClient,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, problem.StatusCode);
    }

    private static HomeAssistantClient CreateHomeAssistantClient(HttpClient http, bool haConfigured)
    {
        var config = new BridgeOptions
        {
            HomeAssistant = haConfigured
                ? new() { ApiUrl = "http://ha.local:8123", Token = "token" }
                : new()
        };
        if (haConfigured)
            http.BaseAddress = new Uri($"{config.HomeAssistant.ApiUrl}/");

        return new HomeAssistantClient(http, Options.Create(config), NullLogger<HomeAssistantClient>.Instance);
    }
}
