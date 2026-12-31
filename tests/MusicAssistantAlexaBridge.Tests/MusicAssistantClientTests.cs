using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Models;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class MusicAssistantClientTests
{
    [Fact]
    public async Task SendPlayerCommand_PostsCommandWithBearerToken()
    {
        string? capturedBody = null;
        string? capturedScheme = null;
        string? capturedToken = null;
        Uri? capturedUri = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedUri = req.RequestUri;
            capturedScheme = req.Headers.Authorization?.Scheme;
            capturedToken = req.Headers.Authorization?.Parameter;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "ma-secret");

        var result = await client.SendPlayerCommandAsync("player-1", MusicAssistantPlayerCommand.Next);

        Assert.True(result);
        Assert.Equal("http://ma.local:8095/api", capturedUri?.ToString());
        Assert.Equal("Bearer", capturedScheme);
        Assert.Equal("ma-secret", capturedToken);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("players/cmd/next", doc.RootElement.GetProperty("command").GetString());
        Assert.Equal("player-1", doc.RootElement.GetProperty("args").GetProperty("player_id").GetString());
    }

    [Fact]
    public async Task SendPlayerCommand_ReturnsFalseWhenNotConfigured()
    {
        using var http = new HttpClient();
        var client = CreateClient(http, apiUrl: "", token: "");

        Assert.False(await client.SendPlayerCommandAsync("player-1", MusicAssistantPlayerCommand.Pause));
    }

    [Fact]
    public async Task SendPlayerCommand_ReturnsFalseOnHttpException()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("offline"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "");

        Assert.False(await client.SendPlayerCommandAsync("player-1", MusicAssistantPlayerCommand.Pause));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    public async Task CheckConnection_ReturnsTrueForNon5xx(HttpStatusCode statusCode, bool expected)
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(statusCode));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "");

        Assert.Equal(expected, await client.CheckConnectionAsync());
    }

    [Fact]
    public async Task CheckConnection_ReturnsFalseOnNetworkFailure()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("unreachable"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "");

        Assert.False(await client.CheckConnectionAsync());
    }

    [Theory]
    [InlineData("[{\"player_id\":\"echo-1\",\"playback_state\":\"playing\",\"current_media\":{\"title\":\"Track 1\",\"artist\":\"Artist 1\"}},{\"player_id\":\"echo-2\",\"playback_state\":\"idle\"}]")]
    [InlineData("{\"result\":[{\"player_id\":\"echo-1\",\"playback_state\":\"playing\",\"current_media\":{\"title\":\"Track 1\",\"artist\":\"Artist 1\"}},{\"player_id\":\"echo-2\",\"playback_state\":\"idle\"}]}")]
    public async Task GetPlayers_ParsesArrayAndWrappedResponses(string json)
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json)
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "token");

        var players = await client.GetPlayersAsync();

        Assert.NotNull(players);
        Assert.True(players.TryGetValue("echo-1", out var echo1));
        Assert.Equal("Track 1", echo1.Title);
        Assert.Equal("Artist 1", echo1.Artist);
        Assert.True(players.TryGetValue("echo-2", out var echo2));
        Assert.Null(echo2.Title);
    }

    [Fact]
    public async Task GetPlayers_ReturnsNullWhenUnconfiguredOrUnreachable()
    {
        using var unconfiguredHttp = new HttpClient();
        var unconfigured = CreateClient(unconfiguredHttp, "", "");
        Assert.Null(await unconfigured.GetPlayersAsync());

        var failingHandler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("offline"));
        using var failingHttp = new HttpClient(failingHandler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var failing = CreateClient(failingHttp, "http://ma.local:8095", "");
        Assert.Null(await failing.GetPlayersAsync());
    }

    [Fact]
    public async Task CachedClient_CachesPlayersAndHealthWithinTtl()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        var calls = 0;
        var handler = new StubHttpMessageHandler(req =>
        {
            Interlocked.Increment(ref calls);
            var body = req.Method == HttpMethod.Post
                ? "[{\"player_id\":\"echo-1\",\"name\":\"Echo 1\"}]"
                : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        using var client = new CachedMusicAssistantClient(
            new SingleHttpClientFactory(http),
            Options.Create(new BridgeOptions { MusicAssistant = new() { ApiUrl = "http://ma.local:8095" } }),
            NullLogger<MusicAssistantClient>.Instance,
            clock);

        Assert.NotNull(await client.GetPlayersAsync());
        Assert.NotNull(await client.GetPlayersAsync());
        Assert.Equal(1, calls);

        Assert.True(await client.CheckConnectionAsync());
        Assert.True(await client.CheckConnectionAsync());
        Assert.Equal(2, calls);

        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.NotNull(await client.GetPlayersAsync());
        Assert.True(await client.CheckConnectionAsync());
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task CachedClient_CoalescesConcurrentPlayerAndHealthRefreshes()
    {
        var playerCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePlayerCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHealthCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var playerCalls = 0;
        var healthCalls = 0;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            if (request.Method == HttpMethod.Post)
            {
                Interlocked.Increment(ref playerCalls);
                playerCallStarted.TrySetResult();
                await releasePlayerCall.Task.WaitAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[{\"player_id\":\"echo-1\"}]")
                };
            }

            Interlocked.Increment(ref healthCalls);
            healthCallStarted.TrySetResult();
            await releaseHealthCall.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        using var client = new CachedMusicAssistantClient(
            new SingleHttpClientFactory(http),
            Options.Create(new BridgeOptions { MusicAssistant = new() { ApiUrl = "http://ma.local:8095" } }),
            NullLogger<MusicAssistantClient>.Instance,
            TimeProvider.System);

        var playerRequests = new[] { client.GetPlayersAsync(), client.GetPlayersAsync() };
        await playerCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        releasePlayerCall.SetResult();
        await Task.WhenAll(playerRequests);
        Assert.Equal(1, playerCalls);

        var healthRequests = new[] { client.CheckConnectionAsync(), client.CheckConnectionAsync() };
        await healthCallStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        releaseHealthCall.SetResult();
        await Task.WhenAll(healthRequests);
        Assert.Equal(1, healthCalls);
    }

    [Fact]
    public async Task GetActiveQueue_ParsesReadyWithCurrentIndexEmptyAndUnreachable()
    {
        using var unconfiguredHttp = new HttpClient();
        var unconfigured = CreateClient(unconfiguredHttp, "", "");
        var unconfiguredResult = await unconfigured.GetActiveQueueAsync("player-1");
        Assert.Equal(MusicAssistantQueueProbeStatus.Unreachable, unconfiguredResult.Status);

        var statusCode = HttpStatusCode.OK;
        var body = """{"result":{"queue_id":"q-1","current_index":4,"items":10}}""";
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body)
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "token");

        var ready = await client.GetActiveQueueAsync("player-1");
        Assert.Equal(MusicAssistantQueueProbeStatus.Ready, ready.Status);
        Assert.Equal("q-1", ready.QueueId);
        Assert.Equal(4, ready.CurrentIndex);

        body = """{"result":{"queue_id":"q-1","items":0}}""";
        var emptyItems = await client.GetActiveQueueAsync("player-1");
        Assert.Equal(MusicAssistantQueueProbeStatus.Empty, emptyItems.Status);
        Assert.Equal("q-1", emptyItems.QueueId);
        Assert.Null(emptyItems.CurrentIndex);

        body = """{"result":null}""";
        var emptyNull = await client.GetActiveQueueAsync("player-1");
        Assert.Equal(MusicAssistantQueueProbeStatus.Empty, emptyNull.Status);
        Assert.Null(emptyNull.QueueId);

        statusCode = HttpStatusCode.BadGateway;
        var unreachable = await client.GetActiveQueueAsync("player-1");
        Assert.Equal(MusicAssistantQueueProbeStatus.Unreachable, unreachable.Status);
    }

    [Fact]
    public async Task QueueControlCommands_PostExpectedPayloadsAndValidateInputs()
    {
        var capturedBodies = new List<string>();
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedBodies.Add(await req.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://ma.local:8095/") };
        var client = CreateClient(http, "http://ma.local:8095", "token");

        Assert.False(await client.PlayQueueIndexAsync("q-1", -1));
        Assert.True(await client.PlayQueueIndexAsync("q-1", 3));
        Assert.True(await client.SetQueueRepeatAsync("q-1", MusicAssistantRepeatMode.All));
        Assert.True(await client.SetQueueRepeatAsync("q-1", MusicAssistantRepeatMode.One));
        Assert.True(await client.SetQueueRepeatAsync("q-1", MusicAssistantRepeatMode.Off));
        Assert.True(await client.SetQueueShuffleAsync("q-1", true));
        Assert.True(await client.SetQueueShuffleAsync("q-1", false));

        Assert.Equal(6, capturedBodies.Count);

        using var playIndexDoc = JsonDocument.Parse(capturedBodies[0]);
        Assert.Equal("player_queues/play_index", playIndexDoc.RootElement.GetProperty("command").GetString());
        Assert.Equal("q-1", playIndexDoc.RootElement.GetProperty("args").GetProperty("queue_id").GetString());
        Assert.Equal(3, playIndexDoc.RootElement.GetProperty("args").GetProperty("index").GetInt32());

        using var repeatAllDoc = JsonDocument.Parse(capturedBodies[1]);
        Assert.Equal("player_queues/repeat", repeatAllDoc.RootElement.GetProperty("command").GetString());
        Assert.Equal("all", repeatAllDoc.RootElement.GetProperty("args").GetProperty("repeat_mode").GetString());

        using var repeatOneDoc = JsonDocument.Parse(capturedBodies[2]);
        Assert.Equal("one", repeatOneDoc.RootElement.GetProperty("args").GetProperty("repeat_mode").GetString());

        using var repeatOffDoc = JsonDocument.Parse(capturedBodies[3]);
        Assert.Equal("off", repeatOffDoc.RootElement.GetProperty("args").GetProperty("repeat_mode").GetString());

        using var shuffleOnDoc = JsonDocument.Parse(capturedBodies[4]);
        Assert.Equal("player_queues/shuffle", shuffleOnDoc.RootElement.GetProperty("command").GetString());
        Assert.True(shuffleOnDoc.RootElement.GetProperty("args").GetProperty("shuffle_enabled").GetBoolean());

        using var shuffleOffDoc = JsonDocument.Parse(capturedBodies[5]);
        Assert.False(shuffleOffDoc.RootElement.GetProperty("args").GetProperty("shuffle_enabled").GetBoolean());
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static MusicAssistantClient CreateClient(HttpClient http, string apiUrl, string token) =>
        new(
            http,
            Options.Create(new BridgeOptions
            {
                MusicAssistant = new() { ApiUrl = apiUrl, Token = token }
            }),
            NullLogger<MusicAssistantClient>.Instance);
}
