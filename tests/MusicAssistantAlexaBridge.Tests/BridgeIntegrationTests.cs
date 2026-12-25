using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class BridgeIntegrationTests : IDisposable
{
    private const string TestUsername = "bridge_user";
    private const string TestPassword = "integration-test-password-1234";
    private const string TestSkillId = "amzn1.ask.skill.integration-test";
    private readonly BridgeWebApplicationFactory _factory = new();

    [Fact]
    public async Task HealthEndpoint_ReturnsOkWithoutAuthOnPrivatePort_And404OnPublicPort()
    {
        using var client = _factory.CreateClient();

        using var privateResponse = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, privateResponse.StatusCode);
        using var doc = JsonDocument.Parse(await privateResponse.Content.ReadAsStringAsync());
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());

        using var publicRequest = new HttpRequestMessage(HttpMethod.Get, "/health");
        publicRequest.Headers.Add("X-Test-Local-Port", "8550");
        using var publicResponse = await client.SendAsync(publicRequest);
        Assert.Equal(HttpStatusCode.NotFound, publicResponse.StatusCode);
    }

    [Fact]
    public async Task DualPortIsolation_BlocksAlexaOnPrivatePort_AndBlocksApiOnPublicPort()
    {
        using var client = _factory.CreateClient();

        using var alexaOnPrivate = new HttpRequestMessage(HttpMethod.Post, "/alexa")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        using var privateResponse = await client.SendAsync(alexaOnPrivate);
        Assert.Equal(HttpStatusCode.NotFound, privateResponse.StatusCode);

        using var apiOnPublic = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard");
        apiOnPublic.Headers.Add("X-Test-Local-Port", "8550");
        apiOnPublic.Headers.Authorization = CreateBasicAuth();
        using var publicResponse = await client.SendAsync(apiOnPublic);
        Assert.Equal(HttpStatusCode.NotFound, publicResponse.StatusCode);
    }

    [Fact]
    public async Task Authentication_RequiresBasicAuthOrTrustedHomeAssistantIngress()
    {
        using var client = _factory.CreateClient();

        using var unauthResponse = await client.GetAsync("/api/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

        using var basicRequest = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard");
        basicRequest.Headers.Authorization = CreateBasicAuth();
        using var basicResponse = await client.SendAsync(basicRequest);
        Assert.Equal(HttpStatusCode.OK, basicResponse.StatusCode);

        using var ingressRequest = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard");
        ingressRequest.Headers.Add("X-Test-Remote-Ip", "172.30.32.2");
        ingressRequest.Headers.Add("X-Ingress-Path", "/api/hassio_ingress/token");
        using var ingressResponse = await client.SendAsync(ingressRequest);
        Assert.Equal(HttpStatusCode.OK, ingressResponse.StatusCode);
    }

    [Fact]
    public async Task PushUrl_ValidatesPayloadSetsConnectionCloseAndServesLatestUrl()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateBasicAuth();

        using var invalidResponse = await client.PostAsJsonAsync("/ma/push-url", new { title = "Missing URL" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        using var validResponse = await client.PostAsJsonAsync("/ma/push-url", new
        {
            streamUrl = "http://192.168.1.50:8097/flow/track.mp3",
            title = "Integration Song",
            artist = "Test Artist"
        });
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        Assert.Contains("close", validResponse.Headers.Connection, StringComparer.OrdinalIgnoreCase);

        using var pushDoc = JsonDocument.Parse(await validResponse.Content.ReadAsStringAsync());
        Assert.Equal("https://stream.example.test/flow/track.mp3", pushDoc.RootElement.GetProperty("streamUrl").GetString());

        using var latestResponse = await client.GetAsync("/ma/latest-url");
        Assert.Equal(HttpStatusCode.OK, latestResponse.StatusCode);
        using var latestDoc = JsonDocument.Parse(await latestResponse.Content.ReadAsStringAsync());
        Assert.Equal("Integration Song", latestDoc.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task DevicesLifecycle_UpsertsListsWithHeaderAndDeletesOverHttp()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateBasicAuth();

        using var badPut = await client.PutAsJsonAsync("/api/devices", new { deviceId = "" });
        Assert.Equal(HttpStatusCode.BadRequest, badPut.StatusCode);

        using var putResponse = await client.PutAsJsonAsync("/api/devices", new
        {
            deviceId = "echo-integration-1",
            friendlyName = "Studio Echo",
            playerId = "pl_studio"
        });
        Assert.Equal(HttpStatusCode.NoContent, putResponse.StatusCode);

        using var listResponse = await client.GetAsync("/api/devices");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        Assert.True(listResponse.Headers.TryGetValues("X-MusicAssistant-Api-Configured", out var headerValues));
        Assert.Equal("false", Assert.Single(headerValues));

        using var listDoc = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var device = Assert.Single(listDoc.RootElement.EnumerateArray());
        Assert.Equal("Studio Echo", device.GetProperty("friendlyName").GetString());

        using var playersResponse = await client.GetAsync("/api/devices/players");
        Assert.Equal(HttpStatusCode.OK, playersResponse.StatusCode);
        Assert.Equal("[]", await playersResponse.Content.ReadAsStringAsync());

        using var deleteResponse = await client.DeleteAsync("/api/devices/echo-integration-1");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task AlexaPublicWebhook_AcceptsValidLaunchRequestAndReturnsPlayDirective()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateBasicAuth();

        await client.PostAsJsonAsync("/ma/push-url", new
        {
            streamUrl = "http://192.168.1.50:8097/flow/live.mp3",
            title = "Live Track",
            artist = "Live Artist"
        });

        using var alexaRequest = new HttpRequestMessage(HttpMethod.Post, "/alexa")
        {
            Content = new StringContent(
                $$$"""
                {
                  "context": {
                    "System": {
                      "application": { "applicationId": "{{{TestSkillId}}}" },
                      "device": { "deviceId": "echo-live-1" }
                    }
                  },
                  "request": {
                    "type": "LaunchRequest",
                    "locale": "en-US"
                  }
                }
                """,
                Encoding.UTF8,
                "application/json")
        };
        alexaRequest.Headers.Add("X-Test-Local-Port", "8550");

        using var alexaResponse = await client.SendAsync(alexaRequest);
        Assert.Equal(HttpStatusCode.OK, alexaResponse.StatusCode);
        using var doc = JsonDocument.Parse(await alexaResponse.Content.ReadAsStringAsync());
        var url = doc.RootElement
            .GetProperty("response")
            .GetProperty("directives")[0]
            .GetProperty("audioItem")
            .GetProperty("stream")
            .GetProperty("url")
            .GetString();
        Assert.Equal("https://stream.example.test/flow/live.mp3", url);
    }

    [Fact]
    public async Task OpenApiAndWebPages_AreServedOnPrivatePort()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateBasicAuth();

        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        using var openApiDoc = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        Assert.Equal("Music Assistant Alexa Bridge API", openApiDoc.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.True(openApiDoc.RootElement.GetProperty("paths").TryGetProperty("/ma/push-url", out _));
        Assert.True(openApiDoc.RootElement.GetProperty("paths").TryGetProperty("/api/devices/players", out _));

        foreach (var pagePath in new[] { "/", "/devices", "/setup", "/api/setup" })
        {
            using var pageResponse = await client.GetAsync(pagePath);
            Assert.Equal(HttpStatusCode.OK, pageResponse.StatusCode);
        }
    }

    public void Dispose() => _factory.Dispose();

    private static AuthenticationHeaderValue CreateBasicAuth() =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{TestUsername}:{TestPassword}")));

    private sealed class BridgeWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _dataDir = Path.Combine(Path.GetTempPath(), $"ma-bridge-it-{Guid.NewGuid():N}");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bridge:SkillHostname"] = "alexa.example.test",
                    ["Bridge:Alexa:SkillId"] = TestSkillId,
                    ["Bridge:Alexa:VerifySignature"] = "false",
                    ["Bridge:Authentication:Username"] = TestUsername,
                    ["Bridge:Authentication:Password"] = TestPassword,
                    ["Bridge:MusicAssistant:StreamHostname"] = "stream.example.test",
                    ["Bridge:MusicAssistant:ApiUrl"] = "",
                    ["Bridge:HomeAssistant:TrustIngress"] = "true",
                    ["Bridge:OpenApi:Enabled"] = "true",
                    ["Bridge:Storage:DataDirectory"] = _dataDir,
                    ["Kestrel:Endpoints:AlexaPublic:Url"] = "http://+:8550",
                    ["Kestrel:Endpoints:PrivateApi:Url"] = "http://+:8551"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.Insert(0, ServiceDescriptor.Transient<IStartupFilter, TestConnectionStartupFilter>());
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && Directory.Exists(_dataDir))
                Directory.Delete(_dataDir, recursive: true);
        }
    }

    private sealed class TestConnectionStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.LocalPort =
                        int.TryParse(context.Request.Headers["X-Test-Local-Port"], out var port)
                            ? port
                            : 8551;

                    if (IPAddress.TryParse(context.Request.Headers["X-Test-Remote-Ip"], out var remoteIp))
                        context.Connection.RemoteIpAddress = remoteIp;

                    await nextMiddleware();
                });
                next(app);
            };
    }
}
