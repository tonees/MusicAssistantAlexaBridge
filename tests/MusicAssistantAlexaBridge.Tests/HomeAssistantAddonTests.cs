using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class HomeAssistantAddonTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ha-addon-tests-{Guid.NewGuid():N}");

    [Fact]
    public void OptionsJson_MapsAddonFieldsToBridgeOptions()
    {
        Directory.CreateDirectory(_tempDir);
        var optionsPath = Path.Combine(_tempDir, "options.json");
        File.WriteAllText(optionsPath, JsonSerializer.Serialize(new
        {
            skill_hostname = "gw.example.com",
            skill_id = "amzn1.ask.skill.ha",
            verify_signature = true,
            auth_username = "ha_user",
            auth_password = "a-very-long-home-assistant-password",
            stream_hostname = "stream.example.com",
            music_assistant_api_url = "http://ma.local:8095",
            music_assistant_token = "ma-token",
            dashboard_refresh_interval_seconds = 30,
            openapi_enabled = true
        }));

        var configuration = new ConfigurationBuilder()
            .AddHomeAssistantAddonOptions(optionsPath, _ => null)
            .Build();
        var options = configuration.GetSection("Bridge").Get<BridgeOptions>();

        Assert.NotNull(options);
        Assert.Equal("gw.example.com", options.SkillHostname);
        Assert.Equal("amzn1.ask.skill.ha", options.Alexa.SkillId);
        Assert.True(options.Alexa.VerifySignature);
        Assert.Equal("ha_user", options.Authentication.Username);
        Assert.Equal("a-very-long-home-assistant-password", options.Authentication.Password);
        Assert.Equal("stream.example.com", options.MusicAssistant.StreamHostname);
        Assert.Equal("http://ma.local:8095", options.MusicAssistant.ApiUrl);
        Assert.Equal("ma-token", options.MusicAssistant.Token);
        Assert.Equal(30, options.Dashboard.RefreshIntervalSeconds);
        Assert.True(options.OpenApi.Enabled);
        Assert.False(options.HomeAssistant.TrustIngress);

        var validation = new BridgeOptionsValidator().Validate(Options.DefaultName, options);
        Assert.True(validation.Succeeded);
    }

    [Fact]
    public void SupervisorToken_AutoConfiguresHomeAssistantApiAndTrustIngress()
    {
        var missingPath = Path.Combine(_tempDir, "nonexistent.json");

        var configuration = new ConfigurationBuilder()
            .AddHomeAssistantAddonOptions(missingPath, key => key == "SUPERVISOR_TOKEN" ? "sup-token-123" : null)
            .Build();
        var options = configuration.GetSection("Bridge").Get<BridgeOptions>();

        Assert.NotNull(options);
        Assert.True(options.HomeAssistant.TrustIngress);
        Assert.Equal(HomeAssistantAddonConfigurationExtensions.SupervisorCoreApiUrl, options.HomeAssistant.ApiUrl);
        Assert.Equal("sup-token-123", options.HomeAssistant.Token);
    }

    [Fact]
    public void SupervisorToken_DoesNotOverrideExplicitHomeAssistantCredentials()
    {
        Directory.CreateDirectory(_tempDir);
        var optionsPath = Path.Combine(_tempDir, "options.json");
        File.WriteAllText(optionsPath, JsonSerializer.Serialize(new
        {
            home_assistant_api_url = "http://custom-ha.local:8123",
            home_assistant_token = "custom-token"
        }));

        var configuration = new ConfigurationBuilder()
            .AddHomeAssistantAddonOptions(optionsPath, key => key == "SUPERVISOR_TOKEN" ? "sup-token-123" : null)
            .Build();
        var options = configuration.GetSection("Bridge").Get<BridgeOptions>();

        Assert.NotNull(options);
        Assert.True(options.HomeAssistant.TrustIngress);
        Assert.Equal("http://custom-ha.local:8123", options.HomeAssistant.ApiUrl);
        Assert.Equal("custom-token", options.HomeAssistant.Token);
    }

    [Theory]
    [InlineData("172.30.32.2")]
    [InlineData("::ffff:172.30.32.2")]
    public async Task IngressAuth_SucceedsFromSupervisorIpWithIngressHeader(string remoteIp)
    {
        var setup = CreateAuthHandler(trustIngress: true, remoteIp, "/api/hassio_ingress/abc123");

        await setup.Handler.InitializeAsync(CreateScheme(), setup.Context);
        var result = await setup.Handler.AuthenticateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal("homeassistant-ingress", result.Principal?.FindFirstValue(ClaimTypes.Name));
    }

    [Theory]
    [InlineData(true, "192.168.1.50", "/api/hassio_ingress/abc123")]
    [InlineData(true, "172.30.32.2", null)]
    [InlineData(false, "172.30.32.2", "/api/hassio_ingress/abc123")]
    public async Task IngressAuth_DoesNotAuthenticateWhenUntrustedOrInvalid(
        bool trustIngress,
        string remoteIp,
        string? ingressPath)
    {
        var setup = CreateAuthHandler(trustIngress, remoteIp, ingressPath);

        await setup.Handler.InitializeAsync(CreateScheme(), setup.Context);
        var result = await setup.Handler.AuthenticateAsync();

        Assert.False(result.Succeeded);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static AuthHandlerContext CreateAuthHandler(
        bool trustIngress,
        string remoteIp,
        string? ingressPath)
    {
        var bridgeOptions = Options.Create(new BridgeOptions
        {
            Authentication = new()
            {
                Username = "bridge-user",
                Password = "temporary-test-password"
            },
            HomeAssistant = new()
            {
                TrustIngress = trustIngress
            }
        });
        var handler = new BasicAuthenticationHandler(
            new StaticOptionsMonitor<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions()),
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            bridgeOptions);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        if (ingressPath is not null)
            context.Request.Headers["X-Ingress-Path"] = ingressPath;

        return new AuthHandlerContext(handler, context);
    }

    private sealed record AuthHandlerContext(BasicAuthenticationHandler Handler, DefaultHttpContext Context);

    private static AuthenticationScheme CreateScheme() =>
        new(
            BasicAuthenticationHandler.SchemeName,
            BasicAuthenticationHandler.SchemeName,
            typeof(BasicAuthenticationHandler));

    private sealed class StaticOptionsMonitor<TOptions>(TOptions value) : IOptionsMonitor<TOptions>
        where TOptions : class
    {
        public TOptions CurrentValue => value;
        public TOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
    }
}
