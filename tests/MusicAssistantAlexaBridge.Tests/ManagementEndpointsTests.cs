using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Endpoints;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class ManagementEndpointsTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), $"mgmt-ctrl-tests-{Guid.NewGuid():N}");

    [Fact]
    public async Task DevicesEndpoints_UpsertsListsWithPlaybackAndDeletesDevice()
    {
        var deviceStore = await CreateInitializedDeviceStoreAsync();
        var playbackStore = new InMemoryPlaybackStateStore();
        using var maHttp = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "[{\"player_id\":\"player-1\",\"playback_state\":\"playing\",\"current_media\":{\"title\":\"Live Track\",\"artist\":\"Live Artist\",\"album\":\"Live Album\",\"image_url\":\"https://cdn.example.test/live.jpg\"}}]")
            }))
        {
            BaseAddress = new Uri("http://ma.local:8095/")
        };
        var options = Options.Create(new BridgeOptions { MusicAssistant = new() { ApiUrl = "http://ma.local:8095" } });
        var maClient = new MusicAssistantClient(
            maHttp,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var urlNormalizer = new StreamUrlNormalizer(options);

        var upsertResult = await DevicesEndpoints.UpsertDevice(
            new UpsertDeviceRequestDto("echo-1", "Living Room", "player-1"),
            deviceStore,
            CancellationToken.None);
        Assert.IsType<NoContent>(upsertResult);

        playbackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto("https://media.example.test/a.mp3", Title: "Song A", Artist: "Artist A"),
            DevicePlaybackStatus.Playing);

        var ok = await DevicesEndpoints.GetDevices(
            deviceStore,
            playbackStore,
            maClient,
            urlNormalizer,
            TimeProvider.System,
            new DefaultHttpContext().Response,
            CancellationToken.None);
        var devices = Assert.IsAssignableFrom<IReadOnlyList<DeviceResponseDto>>(ok.Value);
        var device = Assert.Single(devices);
        Assert.Equal("echo-1", device.DeviceId);
        Assert.Equal("Living Room", device.FriendlyName);
        Assert.Equal("player-1", device.PlayerId);
        Assert.True(device.PlayerVerified);
        Assert.Equal(DevicePlaybackStatus.Playing, device.Playback?.Status);
        Assert.Equal("Live Track", device.Playback?.Title);
        Assert.Equal("Live Artist", device.Playback?.Artist);
        Assert.Equal("https://cdn.example.test/live.jpg", device.Playback?.ImageUrl);
        Assert.Equal("https://media.example.test/a.mp3", device.Playback?.StreamUrl);

        var deleteResult = await DevicesEndpoints.DeleteDevice("echo-1", deviceStore, playbackStore, CancellationToken.None);
        Assert.IsType<NoContent>(deleteResult);

        var afterDelete = await DevicesEndpoints.GetDevices(
            deviceStore,
            playbackStore,
            maClient,
            urlNormalizer,
            TimeProvider.System,
            new DefaultHttpContext().Response,
            CancellationToken.None);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<DeviceResponseDto>>(afterDelete.Value));
        Assert.Null(playbackStore.GetDevicePlayback("echo-1"));

        var playersOk = await DevicesEndpoints.GetMusicAssistantPlayers(maClient, CancellationToken.None);
        var playerOption = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<MusicAssistantPlayerOptionDto>>(playersOk.Value));
        Assert.Equal("player-1", playerOption.PlayerId);
    }

    [Fact]
    public async Task DevicesEndpoint_KeepsBridgeStoppedStatusEvenWhenMaReportsPlaying()
    {
        var deviceStore = await CreateInitializedDeviceStoreAsync();
        var playbackStore = new InMemoryPlaybackStateStore();
        using var maHttp = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "[{\"player_id\":\"player-kitchen\",\"playback_state\":\"playing\",\"current_media\":{\"title\":\"Stale MA Radio\"}}]")
            }))
        {
            BaseAddress = new Uri("http://ma.local:8095/")
        };
        var options = Options.Create(new BridgeOptions { MusicAssistant = new() { ApiUrl = "http://ma.local:8095" } });
        var maClient = new MusicAssistantClient(maHttp, options, NullLogger<MusicAssistantClient>.Instance);
        var urlNormalizer = new StreamUrlNormalizer(options);

        await deviceStore.UpsertDeviceAsync("echo-1", "Kitchen Echo", "player-kitchen");
        await deviceStore.UpsertDeviceAsync("echo-2", "Living Room Echo", "player-kitchen");
        playbackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto("https://media.example.test/old-ma.mp3", Title: "Last Bridge Track"),
            DevicePlaybackStatus.Stopped);

        var ok = await DevicesEndpoints.GetDevices(
            deviceStore,
            playbackStore,
            maClient,
            urlNormalizer,
            TimeProvider.System,
            new DefaultHttpContext().Response,
            CancellationToken.None);

        var devices = Assert.IsAssignableFrom<IReadOnlyList<DeviceResponseDto>>(ok.Value);
        var stoppedEcho = Assert.Single(devices, d => d.DeviceId == "echo-1");
        Assert.Equal(DevicePlaybackStatus.Stopped, stoppedEcho.Playback?.Status);
        Assert.Equal("Last Bridge Track", stoppedEcho.Playback?.Title);

        var idleEcho = Assert.Single(devices, d => d.DeviceId == "echo-2");
        Assert.Null(idleEcho.Playback);
    }

    [Fact]
    public async Task DevicesEndpoint_ResolvesLocalMusicAssistantArtworkUrlToProxyPath()
    {
        var deviceStore = await CreateInitializedDeviceStoreAsync();
        var playbackStore = new InMemoryPlaybackStateStore();
        const string localArtworkUrl = "http://192.168.1.50:8095/imageproxy?path=cover.jpg&provider=spotify";
        using var maHttp = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "[{\"player_id\":\"player-1\",\"playback_state\":\"playing\",\"current_media\":{\"title\":\"Local Cover Track\",\"image_url\":\"" + localArtworkUrl + "\"}}]")
            }))
        {
            BaseAddress = new Uri("http://ma.local:8095/")
        };
        var options = Options.Create(new BridgeOptions { MusicAssistant = new() { ApiUrl = "http://ma.local:8095" } });
        var maClient = new MusicAssistantClient(maHttp, options, NullLogger<MusicAssistantClient>.Instance);
        var urlNormalizer = new StreamUrlNormalizer(options);

        await deviceStore.UpsertDeviceAsync("echo-1", "Living Room", "player-1");
        playbackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto("https://media.example.test/a.mp3", Title: "Song A"),
            DevicePlaybackStatus.Playing);

        var ok = await DevicesEndpoints.GetDevices(
            deviceStore,
            playbackStore,
            maClient,
            urlNormalizer,
            TimeProvider.System,
            new DefaultHttpContext().Response,
            CancellationToken.None);

        var device = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<DeviceResponseDto>>(ok.Value));
        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy?path=cover.jpg&provider=spotify")}",
            device.Playback?.ImageUrl);
    }

    [Fact]
    public async Task DashboardEndpoints_ReturnsAggregatedBridgeStatus()
    {
        var playbackStore = new InMemoryPlaybackStateStore();
        var logStore = new InMemoryInvocationLogStore();
        playbackStore.LatestStream = new StreamPayloadDto(
            "https://flow.example.com/track.mp3",
            Title: "Track 1",
            Artist: "Artist 1");
        logStore.AddLog("LaunchRequest", null, "echo-1", "Play: Track 1");

        var config = new BridgeOptions
        {
            SkillHostname = "gw.example.com",
            Alexa = new() { SkillId = "amzn1.ask.skill.abc", VerifySignature = true },
            Dashboard = new() { RefreshIntervalSeconds = 15 },
            MusicAssistant = new() { ApiUrl = "http://ma.local:8095" },
            HomeAssistant = new() { ApiUrl = "http://ha.local:8123", Token = "secret" }
        };
        var options = Options.Create(config);

        using var maHttp = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)))
        {
            BaseAddress = new Uri("http://ma.local:8095/")
        };
        using var haHttp = new HttpClient { BaseAddress = new Uri("http://ha.local:8123/") };
        var maClient = new MusicAssistantClient(maHttp, options, NullLogger<MusicAssistantClient>.Instance);
        var haClient = new HomeAssistantClient(haHttp, options, NullLogger<HomeAssistantClient>.Instance);

        var ok = await DashboardEndpoints.GetDashboard(
            options,
            playbackStore,
            logStore,
            maClient,
            haClient,
            new StreamUrlNormalizer(options),
            CancellationToken.None);

        var dto = Assert.IsType<DashboardResponseDto>(ok.Value);
        Assert.True(dto.SignatureVerified);
        Assert.Equal(15, dto.RefreshIntervalSeconds);
        Assert.True(dto.Skill.Configured);
        Assert.Equal("https://gw.example.com/alexa", dto.Skill.Endpoint);
        Assert.Equal("flow.example.com", dto.Stream?.Host);
        Assert.Equal("https://flow.example.com/track.mp3", dto.Stream?.StreamUrl);
        Assert.True(dto.MusicAssistantApi.Configured);
        Assert.True(dto.MusicAssistantApi.Reachable);
        Assert.False(dto.MusicAssistantApi.StreamHostnameConfigured);
        Assert.True(dto.HomeAssistant.Configured);
        Assert.Single(dto.Invocations);
    }

    [Theory]
    [InlineData("gw.example.com", "amzn1.ask.skill.123", "https://gw.example.com/alexa", true)]
    [InlineData("", "", "https://alexa.example.com/alexa", false)]
    public void SetupEndpoints_ReturnsEndpointStatusAndMultilingualModels(
        string hostname,
        string skillId,
        string expectedEndpoint,
        bool expectedConfigured)
    {
        var catalog = new FileInteractionModelCatalog(Path.Combine(AppContext.BaseDirectory, "InteractionModels"));
        var ok = SetupEndpoints.GetSetup(
            Options.Create(new BridgeOptions
            {
                SkillHostname = hostname,
                Alexa = new() { SkillId = skillId }
            }),
            catalog);

        var dto = Assert.IsType<SetupResponseDto>(ok.Value);
        Assert.Equal(expectedEndpoint, dto.EndpointUrl);
        Assert.Equal(expectedConfigured, dto.SkillConfigured);
        Assert.Contains("PlayMusicIntent", dto.ModelJson);
        Assert.Contains(dto.Locales, l =>
            l.Locale == "it-IT" &&
            l.Label == "it-IT" &&
            l.ModelJson.Contains("riproduci musica"));
        Assert.Contains(dto.Locales, l =>
            l.Locale == "en-US" &&
            l.Label == "en-US" &&
            l.ModelJson.Contains("play music"));
        Assert.Contains(dto.Locales, l =>
            l.Locale == "nl-NL" &&
            l.Label == "nl-NL" &&
            l.ModelJson.Contains("speel muziek"));
    }

    [Fact]
    public void FileInteractionModelCatalog_AutomaticallyDiscoversNewJsonFiles()
    {
        var modelsDir = Path.Combine(_dataDir, "models");
        Directory.CreateDirectory(modelsDir);
        File.WriteAllText(Path.Combine(modelsDir, "nl-NL.json"), "{\"interactionModel\":{}}");

        var catalog = new FileInteractionModelCatalog(modelsDir);
        var models = catalog.GetSetupModels();

        var model = Assert.Single(models);
        Assert.Equal("nl-NL", model.Locale);
        Assert.Equal("nl-NL", model.Label);
        Assert.Equal("{\"interactionModel\":{}}", model.ModelJson);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
            Directory.Delete(_dataDir, recursive: true);
    }

    private static Task<InMemoryDeviceStore> CreateInitializedDeviceStoreAsync() =>
        Task.FromResult(new InMemoryDeviceStore());
}
