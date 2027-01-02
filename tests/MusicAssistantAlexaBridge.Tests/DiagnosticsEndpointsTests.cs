using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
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

public sealed class DiagnosticsEndpointsTests
{
    private static readonly DateTimeOffset FixedNow = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetDiagnostics_ReturnsSanitizedSummaryWithNoStoreHeader()
    {
        var clock = new FixedTimeProvider(FixedNow);
        var deviceStore = new InMemoryDeviceStore(clock);
        var playbackStore = new InMemoryPlaybackStateStore(clock);
        var logStore = new InMemoryInvocationLogStore();

        const string secretSkillId = "amzn1.ask.skill.super-secret-id";
        const string secretSkillHost = "private-skill.example.internal";
        const string secretStreamHost = "private-stream.example.internal";
        const string secretMaApiUrl = "http://192.168.99.42:8095";
        const string secretMaToken = "ma-ultra-secret-token";
        const string secretHaToken = "ha-ultra-secret-token";
        const string secretDeviceId = "amzn1.ask.device.SECRETDEVICE1";
        const string secretFriendlyName = "Sample Bedroom Echo";
        const string secretPlayerId = "player_secret_bedroom";
        const string secretStreamUrl = $"https://{secretStreamHost}/flow/room/{secretPlayerId}/track.mp3";

        await deviceStore.UpsertDeviceAsync(secretDeviceId, secretFriendlyName, secretPlayerId);
        await deviceStore.TouchDeviceAsync(secretDeviceId, "it-IT");
        await deviceStore.UpsertDeviceAsync("amzn1.ask.device.UNLINKED2", "Guest Room", "");

        playbackStore.LatestStream = new StreamPayloadDto(
            StreamUrl: secretStreamUrl,
            Title: "Private Song",
            Artist: "Private Artist",
            Album: "Private Album",
            ImageUrl: null,
            PlayerId: secretPlayerId,
            UpdatedAtUtc: FixedNow.UtcDateTime,
            LocalImageUrl: "/imageproxy?path=cover.jpg");
        playbackStore.TrackDevicePlayback(secretDeviceId, playbackStore.LatestStream, DevicePlaybackStatus.Playing);
        logStore.AddLog("IntentRequest", "AMAZON.PauseIntent", secretDeviceId, "AudioPlayer.Stop");

        var options = Options.Create(new BridgeOptions
        {
            SkillHostname = secretSkillHost,
            Alexa = new() { SkillId = secretSkillId, VerifySignature = true },
            Dashboard = new() { RefreshIntervalSeconds = 10 },
            MusicAssistant = new()
            {
                ApiUrl = secretMaApiUrl,
                Token = secretMaToken,
                StreamHostname = secretStreamHost
            },
            HomeAssistant = new()
            {
                ApiUrl = "http://192.168.99.40:8123",
                Token = secretHaToken,
                TrustIngress = true
            }
        });

        using var maHttp = new HttpClient(new StubHttpMessageHandler(req =>
        {
            var body = req.RequestUri?.AbsolutePath == "/api"
                ? $"[{{\"player_id\":\"{secretPlayerId}\",\"name\":\"Bedroom\"}}]"
                : "";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }))
        {
            BaseAddress = new Uri($"{secretMaApiUrl}/")
        };
        using var haHttp = new HttpClient { BaseAddress = new Uri("http://192.168.99.40:8123/") };
        var maClient = new MusicAssistantClient(maHttp, options, NullLogger<MusicAssistantClient>.Instance);
        var haClient = new HomeAssistantClient(haHttp, options, NullLogger<HomeAssistantClient>.Instance);
        var httpContext = new DefaultHttpContext();

        var ok = await DiagnosticsEndpoints.GetDiagnostics(
            options,
            deviceStore,
            playbackStore,
            logStore,
            maClient,
            haClient,
            clock,
            httpContext.Response,
            CancellationToken.None);

        var dto = Assert.IsType<DiagnosticsResponseDto>(ok.Value);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl.ToString());
        Assert.Equal(BridgeVersion.Current, dto.Version);
        Assert.True(dto.Configuration.SkillIdConfigured);
        Assert.True(dto.Configuration.SkillHostnameConfigured);
        Assert.True(dto.Configuration.StreamHostnameConfigured);
        Assert.True(dto.Configuration.VerifySignature);
        Assert.True(dto.Configuration.MusicAssistantApiConfigured);
        Assert.True(dto.Configuration.MusicAssistantApiReachable);
        Assert.True(dto.Configuration.MusicAssistantTokenConfigured);
        Assert.True(dto.Configuration.HomeAssistantConfigured);
        Assert.True(dto.Configuration.TrustIngress);
        Assert.Equal(10, dto.Configuration.RefreshIntervalSeconds);

        Assert.True(dto.LatestStream.Present);
        Assert.Equal("flow", dto.LatestStream.PathKind);
        Assert.True(dto.LatestStream.HasTitle);
        Assert.True(dto.LatestStream.HasArtist);
        Assert.True(dto.LatestStream.HasAlbum);
        Assert.False(dto.LatestStream.HasPublicArtwork);
        Assert.True(dto.LatestStream.HasLocalArtwork);

        Assert.Equal(2, dto.Devices.Total);
        Assert.Equal(1, dto.Devices.Linked);
        Assert.Equal(1, dto.Devices.Unlinked);
        Assert.Contains(dto.Devices.Items, d =>
            d.Linked &&
            d.PlayerVerified == true &&
            d.Locale == "it-IT" &&
            d.PlaybackStatus == DevicePlaybackStatus.Playing &&
            d.HasArtwork);
        Assert.Single(dto.RecentInvocations);

        var json = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain(secretSkillId, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretSkillHost, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretStreamHost, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretMaApiUrl, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretMaToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretHaToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretDeviceId, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretFriendlyName, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPlayerId, json, StringComparison.Ordinal);
        Assert.DoesNotContain(secretStreamUrl, json, StringComparison.Ordinal);
    }

    [Fact]
    public void ListenerAccessMiddleware_AllowsDiagnosticsOnlyOnPrivatePort()
    {
        Assert.False(ListenerAccessMiddleware.IsAllowed(
            localPort: 8550,
            publicPort: 8550,
            privatePort: 8551,
            method: HttpMethods.Get,
            path: "/api/diagnostics",
            hasQueryString: false));

        Assert.True(ListenerAccessMiddleware.IsAllowed(
            localPort: 8551,
            publicPort: 8550,
            privatePort: 8551,
            method: HttpMethods.Get,
            path: "/api/diagnostics",
            hasQueryString: false));
    }
}
