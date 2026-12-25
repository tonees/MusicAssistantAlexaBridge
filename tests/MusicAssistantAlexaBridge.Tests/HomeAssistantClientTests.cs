using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class HomeAssistantClientTests
{
    [Fact]
    public async Task VolumeSet_SendsAuthenticatedMediaPlayerServiceCall()
    {
        var handler = new CapturingHandler(HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);
        var client = CreateClient(httpClient);

        var result = await client.SendPlayerCommandAsync(
            "volume_set",
            "media_player.echo_soggiorno",
            0.35);

        Assert.True(result.IsSuccess);
        Assert.Equal((int)HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(
            "http://homeassistant.local:8123/api/services/media_player/volume_set",
            handler.RequestUri?.ToString());
        Assert.Equal("Bearer", handler.AuthorizationScheme);
        Assert.Equal("test-ha-token", handler.AuthorizationParameter);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("media_player.echo_soggiorno", body.RootElement.GetProperty("entity_id").GetString());
        Assert.Equal(0.35, body.RootElement.GetProperty("volume_level").GetDouble());
    }

    [Fact]
    public async Task HomeAssistantFailure_ReturnsItsStatusCode()
    {
        var handler = new CapturingHandler(HttpStatusCode.Unauthorized);
        using var httpClient = new HttpClient(handler);
        var client = CreateClient(httpClient);

        var result = await client.SendPlayerCommandAsync(
            "media_next_track",
            "media_player.echo_soggiorno");

        Assert.False(result.IsSuccess);
        Assert.Equal((int)HttpStatusCode.Unauthorized, result.StatusCode);
    }

    private static HomeAssistantClient CreateClient(HttpClient httpClient)
    {
        var config = new BridgeOptions
        {
            Authentication = new()
            {
                Username = "test",
                Password = "temporary-test-password"
            },
            HomeAssistant = new()
            {
                ApiUrl = "http://homeassistant.local:8123",
                Token = "test-ha-token"
            }
        };
        httpClient.BaseAddress = new Uri($"{config.HomeAssistant.ApiUrl}/");

        return new HomeAssistantClient(
            httpClient,
            Options.Create(config),
            NullLogger<HomeAssistantClient>.Instance);
    }

    private sealed class CapturingHandler(HttpStatusCode responseStatus) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationParameter { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(responseStatus);
        }
    }

}
