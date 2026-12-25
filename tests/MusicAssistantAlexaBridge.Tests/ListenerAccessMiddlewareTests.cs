using Microsoft.Extensions.Configuration;
using MusicAssistantAlexaBridge.Extensions;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class ListenerAccessMiddlewareTests
{
    [Theory]
    [InlineData("POST", "/alexa", false, true)]
    [InlineData("GET", "/alexa", false, false)]
    [InlineData("POST", "/alexa/", false, false)]
    [InlineData("POST", "/alexa/intents", false, false)]
    [InlineData("POST", "/ma/push-url", false, false)]
    [InlineData("POST", "/alexa", true, false)]
    public void PublicListenerOnlyAllowsExactAlexaPost(
        string method,
        string path,
        bool hasQueryString,
        bool expected)
    {
        var allowed = ListenerAccessMiddleware.IsAllowed(
            localPort: 8550,
            publicPort: 8550,
            privatePort: 8551,
            method,
            path,
            hasQueryString);

        Assert.Equal(expected, allowed);
    }

    [Theory]
    [InlineData("POST", "/alexa", false)]
    [InlineData("POST", "/alexa/", false)]
    [InlineData("GET", "/alexa/intents", true)]
    [InlineData("POST", "/alexa/intents", true)]
    [InlineData("POST", "/ma/push-url", true)]
    public void PrivateListenerKeepsCompanionRoutesAndBlocksAlexaCallback(
        string method,
        string path,
        bool expected)
    {
        var allowed = ListenerAccessMiddleware.IsAllowed(
            localPort: 8551,
            publicPort: 8550,
            privatePort: 8551,
            method,
            path,
            hasQueryString: false);

        Assert.Equal(expected, allowed);
    }

    [Fact]
    public void UnknownListenerPortIsRejected()
    {
        var allowed = ListenerAccessMiddleware.IsAllowed(
            localPort: 5052,
            publicPort: 8550,
            privatePort: 8551,
            method: "GET",
            path: "/health",
            hasQueryString: false);

        Assert.False(allowed);
    }

    [Theory]
    [InlineData("http://0.0.0.0:8550", 8550)]
    [InlineData("http://+:8550", 8550)]
    [InlineData("http://*:8551", 8551)]
    [InlineData("http://[::]:8551", 8551)]
    public void ReadEndpointPort_AcceptsWildcardAndDualStackUrls(string url, int expectedPort)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kestrel:Endpoints:PrivateApi:Url"] = url
            })
            .Build();

        Assert.Equal(expectedPort, BridgeServiceCollectionExtensions.ReadEndpointPort(config, "PrivateApi"));
    }
}
