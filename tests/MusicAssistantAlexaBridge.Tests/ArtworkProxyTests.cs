using System.Net;
using System.Net.Http.Headers;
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

public sealed class ArtworkProxyTests
{
    private const string MaApiUrl = "http://ma.local:8095";
    private const string MaToken = "ma-secret-token";

    [Fact]
    public void ResolveUiImageUrl_HandlesPublicHttpsAndMusicAssistantPaths()
    {
        var normalizer = CreateNormalizer(MaApiUrl);

        Assert.Equal(
            "https://cdn.example.com/cover.jpg",
            normalizer.ResolveUiImageUrl("https://cdn.example.com/cover.jpg"));

        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy?path=abc&provider=spotify")}",
            normalizer.ResolveUiImageUrl("http://ma.local:8095/imageproxy?path=abc&provider=spotify"));

        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy?path=abc&provider=spotify")}",
            normalizer.ResolveUiImageUrl("http://192.168.1.50:8095/imageproxy?path=abc&provider=spotify"));

        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy/cover.jpg?size=256")}",
            normalizer.ResolveUiImageUrl("http://192.168.1.50:8097/imageproxy/cover.jpg?size=256"));

        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy?path=abc")}",
            normalizer.ResolveUiImageUrl("/imageproxy?path=abc"));

        var unconfiguredNormalizer = CreateNormalizer("");
        Assert.Null(unconfiguredNormalizer.ExtractMusicAssistantArtworkPath("http://ma.local:8095/imageproxy?path=abc"));
        Assert.Null(unconfiguredNormalizer.ResolveUiImageUrl("http://ma.local:8095/imageproxy?path=abc"));
        Assert.Equal(
            "https://cdn.example.com/cover.jpg",
            unconfiguredNormalizer.ResolveUiImageUrl("https://cdn.example.com/cover.jpg"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("https://evil.test/x")]
    [InlineData("//evil.test/x")]
    [InlineData("/\\evil.test/x")]
    [InlineData("/../secret")]
    [InlineData("/imageproxy/%2e%2e/secret")]
    [InlineData("/@evil.test/x")]
    [InlineData("/a#frag")]
    [InlineData("/a\r\nb")]
    public void TryResolveMusicAssistantArtworkUri_RejectsInvalidOrSsrfPaths(string? path)
    {
        var normalizer = CreateNormalizer(MaApiUrl);

        Assert.False(normalizer.TryResolveMusicAssistantArtworkUri(path, out _));
        Assert.Null(normalizer.ExtractMusicAssistantArtworkPath(path));
    }

    [Fact]
    public async Task GetArtwork_Returns503WhenMusicAssistantApiIsNotConfigured()
    {
        using var http = new HttpClient();
        var options = CreateOptions("", MaToken);
        var normalizer = new StreamUrlNormalizer(options);
        var client = new MusicAssistantClient(
            http,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var httpContext = new DefaultHttpContext();

        var result = await ArtworkEndpoints.GetArtwork(
            "/imageproxy?path=abc",
            client,
            normalizer,
            httpContext.Response,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("//evil.test/x")]
    [InlineData("/../secret")]
    [InlineData("/imageproxy/%2e%2e/secret")]
    public async Task GetArtwork_Returns400OnInvalidOrSsrfPath(string path)
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("Upstream must not be called for invalid paths.")));
        var options = CreateOptions(MaApiUrl, MaToken);
        var normalizer = new StreamUrlNormalizer(options);
        var client = new MusicAssistantClient(
            http,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var httpContext = new DefaultHttpContext();

        var result = await ArtworkEndpoints.GetArtwork(
            path,
            client,
            normalizer,
            httpContext.Response,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task GetArtwork_ReturnsImageWithSecurityHeadersAndForwardsBearerToken()
    {
        var expectedBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
        Uri? requestedUri = null;
        AuthenticationHeaderValue? authorization = null;

        using var http = new HttpClient(new StubHttpMessageHandler(req =>
        {
            requestedUri = req.RequestUri;
            authorization = req.Headers.Authorization;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedBytes)
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return response;
        }));
        var options = CreateOptions(MaApiUrl, MaToken);
        var normalizer = new StreamUrlNormalizer(options);
        var client = new MusicAssistantClient(
            http,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var httpContext = new DefaultHttpContext();

        var result = await ArtworkEndpoints.GetArtwork(
            "/imageproxy?path=cover.jpg",
            client,
            normalizer,
            httpContext.Response,
            CancellationToken.None);

        var file = Assert.IsType<FileContentHttpResult>(result.Result);
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.Equal(expectedBytes, file.FileContents.ToArray());
        Assert.Equal("private, max-age=300", httpContext.Response.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", httpContext.Response.Headers.XContentTypeOptions.ToString());
        Assert.Equal(new Uri($"{MaApiUrl}/imageproxy?path=cover.jpg"), requestedUri);
        Assert.Equal("Bearer", authorization?.Scheme);
        Assert.Equal(MaToken, authorization?.Parameter);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "image/jpeg", 10, StatusCodes.Status404NotFound)]
    [InlineData(HttpStatusCode.OK, "image/jpeg", 0, StatusCodes.Status404NotFound)]
    [InlineData(HttpStatusCode.OK, "text/html", 10, StatusCodes.Status502BadGateway)]
    [InlineData(HttpStatusCode.OK, "image/svg+xml", 10, StatusCodes.Status502BadGateway)]
    [InlineData(HttpStatusCode.Found, "image/jpeg", 10, StatusCodes.Status502BadGateway)]
    [InlineData(HttpStatusCode.InternalServerError, "image/jpeg", 10, StatusCodes.Status502BadGateway)]
    [InlineData(HttpStatusCode.OK, "image/jpeg", (5 * 1024 * 1024) + 1, StatusCodes.Status502BadGateway)]
    public async Task GetArtwork_MapsUpstreamErrorsCorrectly(
        HttpStatusCode statusCode,
        string contentType,
        int bodySize,
        int expectedStatus)
    {
        using var http = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new ByteArrayContent(new byte[bodySize])
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            return response;
        }));
        var options = CreateOptions(MaApiUrl, MaToken);
        var normalizer = new StreamUrlNormalizer(options);
        var client = new MusicAssistantClient(
            http,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var httpContext = new DefaultHttpContext();

        var result = await ArtworkEndpoints.GetArtwork(
            "/imageproxy?path=cover.jpg",
            client,
            normalizer,
            httpContext.Response,
            CancellationToken.None);

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(expectedStatus, problem.StatusCode);
    }

    [Fact]
    public async Task PushUrl_KeepsLatestStreamImageUrlNullWhileDashboardResolvesProxyUrl()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var deviceStore = new InMemoryDeviceStore(clock);
        var playbackStore = new InMemoryPlaybackStateStore(clock);
        var logStore = new InMemoryInvocationLogStore();
        var options = Options.Create(new BridgeOptions
        {
            SkillHostname = "gw.example.com",
            MusicAssistant = new()
            {
                ApiUrl = MaApiUrl,
                StreamHostname = "flow.example.com"
            }
        });
        var normalizer = new StreamUrlNormalizer(options);

        var pushResult = await MusicAssistantEndpoints.PushUrl(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.50:8097/flow/track.mp3",
                Title: "Local Cover",
                ImageUrl: "http://192.168.1.50:8095/imageproxy?path=cover.jpg&provider=spotify"),
            deviceStore,
            playbackStore,
            normalizer,
            clock,
            NullLoggerFactory.Instance,
            CancellationToken.None);

        var pushOk = Assert.IsType<Ok<PushUrlResponseDto>>(pushResult.Result);
        Assert.NotNull(pushOk.Value?.Warning);
        Assert.Null(playbackStore.LatestStream?.ImageUrl);

        using var maHttp = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)))
        {
            BaseAddress = new Uri($"{MaApiUrl}/")
        };
        using var haHttp = new HttpClient();
        var maClient = new MusicAssistantClient(maHttp, options, NullLogger<MusicAssistantClient>.Instance);
        var haClient = new HomeAssistantClient(haHttp, options, NullLogger<HomeAssistantClient>.Instance);

        var dashboardOk = await DashboardEndpoints.GetDashboard(
            options,
            playbackStore,
            logStore,
            maClient,
            haClient,
            normalizer,
            CancellationToken.None);

        Assert.Equal(
            $"api/artwork?path={Uri.EscapeDataString("/imageproxy?path=cover.jpg&provider=spotify")}",
            dashboardOk.Value?.Stream?.ImageUrl);
    }

    [Fact]
    public void ListenerAccessMiddleware_AllowsArtworkOnlyOnPrivatePort()
    {
        Assert.False(ListenerAccessMiddleware.IsAllowed(
            localPort: 8550,
            publicPort: 8550,
            privatePort: 8551,
            method: HttpMethods.Get,
            path: "/api/artwork",
            hasQueryString: true));

        Assert.True(ListenerAccessMiddleware.IsAllowed(
            localPort: 8551,
            publicPort: 8550,
            privatePort: 8551,
            method: HttpMethods.Get,
            path: "/api/artwork",
            hasQueryString: true));
    }

    private static IOptions<BridgeOptions> CreateOptions(string maApiUrl, string maToken = "") =>
        Options.Create(new BridgeOptions
        {
            MusicAssistant = new()
            {
                ApiUrl = maApiUrl,
                Token = maToken
            }
        });

    private static StreamUrlNormalizer CreateNormalizer(string maApiUrl) =>
        new(CreateOptions(maApiUrl));
}
