using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Endpoints;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class MusicAssistantEndpointsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task PushUrl_RewritesHttpStreamUrlUsingStreamHostnameAndPreservesQuery()
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var result = await PushUrlAsync(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/stream/abc.mp3?token=xyz",
                Title: "Song",
                Artist: "Artist",
                ImageUrl: "https://cdn.example.com/cover.jpg"),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        var ok = Assert.IsType<Ok<PushUrlResponseDto>>(result.Result);
        var body = Assert.IsType<PushUrlResponseDto>(ok.Value);
        Assert.Equal("ok", body.Status);
        Assert.Equal("https://flow.example.com/stream/abc.mp3?token=xyz", body.StreamUrl);
        Assert.Null(body.Warning);
        Assert.Equal(FixedNow.UtcDateTime, playbackStore.LatestStream?.UpdatedAtUtc);
        Assert.Equal("https://cdn.example.com/cover.jpg", playbackStore.LatestStream?.ImageUrl);
    }

    [Fact]
    public async Task PushUrl_RejectsHttpStreamUrlWhenNoStreamHostnameConfigured()
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var result = await PushUrlAsync(
            new StreamPayloadDto("http://192.168.1.10:8097/stream.mp3"),
            deviceStore,
            playbackStore,
            streamHostname: "");

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
        Assert.Null(playbackStore.LatestStream);
    }

    [Fact]
    public async Task PushUrl_AcceptsHttpsStreamUrlWithoutStreamHostname()
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var result = await PushUrlAsync(
            new StreamPayloadDto("https://stream.example.com/live.mp3"),
            deviceStore,
            playbackStore,
            streamHostname: "");

        var ok = Assert.IsType<Ok<PushUrlResponseDto>>(result.Result);
        Assert.Equal("https://stream.example.com/live.mp3", ok.Value?.StreamUrl);
    }

    [Theory]
    [InlineData("https://user:pass@stream.example.com/live.mp3")]
    [InlineData("https://stream.example.com/live.mp3#section")]
    [InlineData("ftp://stream.example.com/live.mp3")]
    public async Task PushUrl_RejectsInvalidStreamUrls(string invalidUrl)
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var result = await PushUrlAsync(
            new StreamPayloadDto(invalidUrl),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        var problem = Assert.IsType<ProblemHttpResult>(result.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Fact]
    public async Task PushUrl_DropsNonHttpsImageUrlAndReturnsWarning()
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var result = await PushUrlAsync(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/stream.mp3",
                ImageUrl: "http://192.168.1.10:8095/cover.jpg"),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        var ok = Assert.IsType<Ok<PushUrlResponseDto>>(result.Result);
        Assert.NotNull(ok.Value?.Warning);
        Assert.Null(playbackStore.LatestStream?.ImageUrl);
    }

    [Fact]
    public async Task GetLatestUrl_Returns404WhenEmpty_And200AfterPush()
    {
        var deviceStore = CreateDeviceStore();
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        var missing = Assert.IsType<ProblemHttpResult>(MusicAssistantEndpoints.GetLatestUrl(playbackStore).Result);
        Assert.Equal(StatusCodes.Status404NotFound, missing.StatusCode);

        await PushUrlAsync(
            new StreamPayloadDto("http://192.168.1.10:8097/stream.mp3", Title: "Track"),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");
        var found = Assert.IsType<Ok<StreamPayloadDto>>(MusicAssistantEndpoints.GetLatestUrl(playbackStore).Result);
        Assert.Equal("Track", found.Value?.Title);
    }

    [Fact]
    public async Task PushUrl_WithoutPlayerId_InheritsPlayerIdFromMatchingActiveStreamUrl()
    {
        var deviceStore = CreateDeviceStore();
        await deviceStore.UpsertDeviceAsync("echo-kitchen", "Kitchen", "player-kitchen");
        await deviceStore.UpsertDeviceAsync("echo-living", "Living", "player-living");
        var playbackStore = new InMemoryPlaybackStateStore(new FixedTimeProvider(FixedNow));

        await PushUrlAsync(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/flow/kitchen.mp3",
                Title: "Track 1",
                PlayerId: "player-kitchen"),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        await PushUrlAsync(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/flow/living.mp3",
                Title: "Living Track",
                PlayerId: "player-living"),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        await PushUrlAsync(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/flow/kitchen.mp3",
                Title: "Track 2",
                Artist: "Artist 2",
                PlayerId: null),
            deviceStore,
            playbackStore,
            streamHostname: "flow.example.com");

        Assert.Equal("player-kitchen", playbackStore.LatestStream?.PlayerId);
        Assert.Equal("Track 2", playbackStore.GetDevicePlayback("echo-kitchen")?.Stream.Title);
        Assert.Equal("Artist 2", playbackStore.GetDevicePlayback("echo-kitchen")?.Stream.Artist);
        Assert.Equal("Living Track", playbackStore.GetDevicePlayback("echo-living")?.Stream.Title);
    }

    [Fact]
    public async Task PushUrl_RecordsAutoPairCandidateOnlyWhenPayloadIncludesPlayerId()
    {
        var clock = new ManualTimeProvider(FixedNow);
        var deviceStore = new InMemoryDeviceStore(clock);
        var playbackStore = new InMemoryPlaybackStateStore(clock);
        var options = Options.Create(new BridgeOptions
        {
            MusicAssistant = new() { StreamHostname = "flow.example.com" }
        });
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await MusicAssistantEndpoints.PushUrl(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/flow/kitchen.mp3",
                Title: "Track 1",
                PlayerId: "player-kitchen"),
            deviceStore,
            playbackStore,
            new StreamUrlNormalizer(options),
            clock,
            NullLoggerFactory.Instance,
            CancellationToken.None);

        Assert.Equal("player-kitchen", playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(10));
        await MusicAssistantEndpoints.PushUrl(
            new StreamPayloadDto(
                StreamUrl: "http://192.168.1.10:8097/flow/kitchen.mp3",
                Title: "Track 2",
                PlayerId: null),
            deviceStore,
            playbackStore,
            new StreamUrlNormalizer(options),
            clock,
            NullLoggerFactory.Instance,
            CancellationToken.None);

        Assert.Equal("player-kitchen", playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));
    }

    [Theory]
    [InlineData("http://192.168.1.10:8097/flow/My Echo.mp3", "https://flow.example.com/flow/My%20Echo.mp3")]
    [InlineData("http://192.168.1.10:8097/flow/My%20Echo.mp3", "https://flow.example.com/flow/My%20Echo.mp3")]
    [InlineData("http://192.168.1.10:8097/flow/room/track.flac?token=xyz", "https://flow.example.com/flow/room/track.mp3?token=xyz")]
    [InlineData("http://192.168.1.10:8097/single/room/track.FLAC", "https://flow.example.com/single/room/track.mp3")]
    [InlineData("http://192.168.1.10:8097/source/room/track.flac", "https://flow.example.com/source/room/track.mp3")]
    [InlineData("http://192.168.1.10:8097/pluginsource/room/track.flac", "https://flow.example.com/pluginsource/room/track.mp3")]
    [InlineData("http://192.168.1.10:8097/announcement/room/alert.flac", "https://flow.example.com/announcement/room/alert.mp3")]
    [InlineData("https://radio.example.com/live/stream.flac", "https://flow.example.com/live/stream.flac")]
    public void StreamUrlNormalizer_NormalizesEncodingAndMusicAssistantFlacPaths(string input, string expected)
    {
        var options = Options.Create(new BridgeOptions
        {
            MusicAssistant = new() { StreamHostname = "flow.example.com" }
        });
        var normalizer = new StreamUrlNormalizer(options);

        Assert.Equal(expected, normalizer.RewriteStreamUrl(input));
    }

    [Fact]
    public void StreamUrlNormalizer_PreservesExternalFlacAndEncodingWithoutStreamHostname()
    {
        var options = Options.Create(new BridgeOptions
        {
            MusicAssistant = new() { StreamHostname = "" }
        });
        var normalizer = new StreamUrlNormalizer(options);

        Assert.Equal(
            "https://radio.example.com/live/My%20Show.flac",
            normalizer.RewriteStreamUrl("https://radio.example.com/live/My%20Show.flac"));
        Assert.Equal(
            "https://media.example.com/flow/room/track.mp3",
            normalizer.RewriteStreamUrl("https://media.example.com/flow/room/track.flac"));
    }

    [Theory]
    [InlineData("https://flow.example.com/flow/a/b.mp3", "flow")]
    [InlineData("https://flow.example.com/single/a/b.mp3", "single")]
    [InlineData("https://flow.example.com/source/a/b.mp3", "source")]
    [InlineData("https://flow.example.com/pluginsource/a/b.mp3", "pluginsource")]
    [InlineData("https://flow.example.com/announcement/a/b.mp3", "announcement")]
    [InlineData("https://radio.example.com/live.mp3", "external")]
    [InlineData(null, null)]
    public void StreamUrlNormalizer_ClassifiesStreamPaths(string? url, string? expected) =>
        Assert.Equal(expected, StreamUrlNormalizer.ClassifyStreamPath(url));

    private static InMemoryDeviceStore CreateDeviceStore() => new(new FixedTimeProvider(FixedNow));

    private static Task<Results<Ok<PushUrlResponseDto>, ProblemHttpResult>> PushUrlAsync(
        StreamPayloadDto payload,
        InMemoryDeviceStore deviceStore,
        InMemoryPlaybackStateStore playbackStore,
        string streamHostname)
    {
        var options = Options.Create(new BridgeOptions
        {
            MusicAssistant = new() { StreamHostname = streamHostname }
        });
        return MusicAssistantEndpoints.PushUrl(
            payload,
            deviceStore,
            playbackStore,
            new StreamUrlNormalizer(options),
            new FixedTimeProvider(FixedNow),
            NullLoggerFactory.Instance,
            CancellationToken.None);
    }
}
