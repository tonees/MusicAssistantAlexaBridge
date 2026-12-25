using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;

namespace MusicAssistantAlexaBridge.Services;

public sealed class BasicAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder,
    IOptions<BridgeOptions> bridgeOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Basic";
    private const int MaxAuthorizationHeaderLength = 8192;
    private static readonly IPAddress HomeAssistantIngressIp = IPAddress.Parse("172.30.32.2");
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (IsTrustedHomeAssistantIngressRequest())
        {
            var ingressIdentity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "homeassistant-ingress")],
                Scheme.Name);
            var ingressTicket = new AuthenticationTicket(new ClaimsPrincipal(ingressIdentity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ingressTicket));
        }

        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(header) ||
            !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        if (header.Length > MaxAuthorizationHeaderLength)
            return Task.FromResult(AuthenticateResult.Fail("The Basic authorization header is too long."));

        string decoded;
        try
        {
            var bytes = Convert.FromBase64String(header["Basic ".Length..].Trim());
            decoded = StrictUtf8.GetString(bytes);
        }
        catch (FormatException)
        {
            return Task.FromResult(AuthenticateResult.Fail("The Basic authorization header is invalid."));
        }
        catch (DecoderFallbackException)
        {
            return Task.FromResult(AuthenticateResult.Fail("The Basic authorization header is invalid."));
        }

        var separator = decoded.IndexOf(':');
        if (separator <= 0)
            return Task.FromResult(AuthenticateResult.Fail("The Basic authorization header is invalid."));

        var username = decoded[..separator];
        var password = decoded[(separator + 1)..];
        var configured = bridgeOptions.Value.Authentication;
        var usernameMatches = FixedTimeEqualsString(username, configured.Username);
        var passwordMatches = FixedTimeEqualsString(password, configured.Password);
        if (!usernameMatches || !passwordMatches)
            return Task.FromResult(AuthenticateResult.Fail("Invalid Basic authentication credentials."));

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, username)],
            Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Basic realm=\"MusicAssistantAlexa\"";
        return base.HandleChallengeAsync(properties);
    }

    private bool IsTrustedHomeAssistantIngressRequest()
    {
        if (!bridgeOptions.Value.HomeAssistant.TrustIngress)
            return false;

        var remoteIp = Context.Connection.RemoteIpAddress;
        if (remoteIp is null)
            return false;

        var normalizedIp = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
        if (!normalizedIp.Equals(HomeAssistantIngressIp))
            return false;

        var ingressPath = Request.Headers["X-Ingress-Path"].ToString();
        return !string.IsNullOrWhiteSpace(ingressPath) && ingressPath.StartsWith('/');
    }

    private static bool FixedTimeEqualsString(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(left)),
            SHA256.HashData(Encoding.UTF8.GetBytes(right)));
}
