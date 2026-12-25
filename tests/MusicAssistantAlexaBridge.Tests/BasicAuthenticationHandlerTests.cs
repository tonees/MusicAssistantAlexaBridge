using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class BasicAuthenticationHandlerTests
{
    [Fact]
    public async Task ValidCredentialsAuthenticateTheConfiguredUser()
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes("bridge-user:temporary-test-password"));
        var setup = CreateHandler($"Basic {credentials}");

        await setup.Handler.InitializeAsync(CreateScheme(), setup.Context);
        var result = await setup.Handler.AuthenticateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal("bridge-user", result.Principal?.FindFirstValue(ClaimTypes.Name));
    }

    [Fact]
    public async Task InvalidCredentialsFailAuthentication()
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes("bridge-user:wrong-password"));
        var setup = CreateHandler($"Basic {credentials}");

        await setup.Handler.InitializeAsync(CreateScheme(), setup.Context);
        var result = await setup.Handler.AuthenticateAsync();

        Assert.True(result.Failure is not null);
    }

    [Fact]
    public async Task ChallengeAdvertisesBasicAuthentication()
    {
        var setup = CreateHandler(null);

        await setup.Handler.InitializeAsync(CreateScheme(), setup.Context);
        await setup.Handler.ChallengeAsync(new AuthenticationProperties());

        Assert.Equal(StatusCodes.Status401Unauthorized, setup.Context.Response.StatusCode);
        Assert.Equal(
            "Basic realm=\"MusicAssistantAlexa\"",
            setup.Context.Response.Headers.WWWAuthenticate.ToString());
    }

    private static AuthHandlerContext CreateHandler(
        string? authorizationHeader)
    {
        var bridgeOptions = Options.Create(new BridgeOptions
        {
            Authentication = new AuthenticationSettings
            {
                Username = "bridge-user",
                Password = "temporary-test-password"
            }
        });
        var handler = new BasicAuthenticationHandler(
            new StaticOptionsMonitor<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions()),
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            bridgeOptions);
        var context = new DefaultHttpContext();
        if (authorizationHeader is not null)
            context.Request.Headers.Authorization = authorizationHeader;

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
