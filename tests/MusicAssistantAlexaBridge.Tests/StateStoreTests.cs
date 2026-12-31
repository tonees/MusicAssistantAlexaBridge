using System.Text.Json;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;
using MusicAssistantAlexaBridge.Services;
using MusicAssistantAlexaBridge.Storage.Json;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class StateStoreTests : IDisposable
{
    private readonly string _dataDirectory =
        Path.Combine(Path.GetTempPath(), $"ma-alexa-store-tests-{Guid.NewGuid():N}");

    [Fact]
    public async Task DeviceMappingsPersistToDevicesJsonAcrossStoreInstances()
    {
        using var firstStore = await CreateInitializedDeviceStoreAsync();
        await firstStore.UpsertDeviceAsync("echo-1", "Kitchen Echo", "player-1");
        await firstStore.TouchDeviceAsync("echo-1");

        Assert.True(File.Exists(Path.Combine(_dataDirectory, "devices.json")));

        using var secondStore = await CreateInitializedDeviceStoreAsync();
        var device = await secondStore.GetDeviceAsync("echo-1");

        Assert.Equal("player-1", device?.PlayerId);
        Assert.Equal("Kitchen Echo", device?.FriendlyName);
    }

    [Fact]
    public void DevicePlaybackIsIsolatedAndIgnoresEventsForOlderStreams()
    {
        var playbackStore = new InMemoryPlaybackStateStore();
        playbackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto("https://media.example.test/one.mp3", "Track One", Token: "token-1"),
            DevicePlaybackStatus.Starting);
        playbackStore.TrackDevicePlayback(
            "echo-2",
            new StreamPayloadDto("https://media.example.test/two.mp3", "Track Two", Token: "token-2"),
            DevicePlaybackStatus.Starting);

        playbackStore.UpdateDevicePlayback("echo-1", DevicePlaybackStatus.Stopped, "token-1", 12_000);
        playbackStore.UpdateDevicePlayback("echo-1", DevicePlaybackStatus.Playing, "old-token");

        var firstPlayback = playbackStore.GetDevicePlayback("echo-1");
        var secondPlayback = playbackStore.GetDevicePlayback("echo-2");

        Assert.Equal("Track One", firstPlayback?.Stream.Title);
        Assert.Equal(DevicePlaybackStatus.Stopped, firstPlayback?.Status);
        Assert.Equal(12_000, firstPlayback?.Stream.OffsetInMilliseconds);
        Assert.Equal("Track Two", secondPlayback?.Stream.Title);
        Assert.Equal(DevicePlaybackStatus.Starting, secondPlayback?.Status);
    }

    [Fact]
    public void InvocationLogsAreKeptInMemoryAndLimitedToFiftyEntries()
    {
        var logStore = new InMemoryInvocationLogStore();
        for (var index = 0; index < 55; index++)
            logStore.AddLog("Intent", $"intent-{index}", "echo-1", "OK");

        var logs = logStore.GetLogs();

        Assert.Equal(50, logs.Count);
        Assert.Equal("intent-54", logs[0].IntentName);
        Assert.Equal("intent-5", logs[^1].IntentName);
    }

    [Fact]
    public async Task ExistingDevicesJsonIsLoadedOnInitialize()
    {
        Directory.CreateDirectory(_dataDirectory);
        var existingDevice = new DeviceMappingDto(
            "echo-existing",
            "Bedroom Echo",
            "player-bedroom",
            DateTime.UtcNow);
        await File.WriteAllTextAsync(
            Path.Combine(_dataDirectory, "devices.json"),
            JsonSerializer.Serialize(new[] { existingDevice }));

        using var store = await CreateInitializedDeviceStoreAsync();
        var loaded = await store.GetDeviceAsync("echo-existing");

        Assert.Equal("Bedroom Echo", loaded?.FriendlyName);
        Assert.Equal("player-bedroom", loaded?.PlayerId);
    }

    [Fact]
    public async Task UpdateDevicePlaybackForPlayer_UpdatesLinkedDeviceAndIgnoresMissingPlayerId()
    {
        using var deviceStore = await CreateInitializedDeviceStoreAsync();
        var playbackStore = new InMemoryPlaybackStateStore();
        await deviceStore.UpsertDeviceAsync("echo-1", "Kitchen", "Kitchen Echo");
        var devices = await deviceStore.GetAllDevicesAsync();

        playbackStore.TrackDevicePlayback(
            "echo-1",
            new StreamPayloadDto("https://flow.example.com/stream.mp3", "Song 1", PlayerId: "Kitchen Echo", Token: "tok-1"),
            DevicePlaybackStatus.Playing);

        playbackStore.UpdateDevicePlaybackForPlayer(
            new StreamPayloadDto("https://flow.example.com/other.mp3", "Ignored Song", PlayerId: null, Token: "tok-2"),
            devices);
        Assert.Equal("Song 1", playbackStore.GetDevicePlayback("echo-1")?.Stream.Title);

        playbackStore.UpdateDevicePlaybackForPlayer(
            new StreamPayloadDto("https://flow.example.com/stream.mp3", "Song 2", Artist: "Artist 2", PlayerId: "kitchen echo", Token: "tok-new"),
            devices);
        var updated = playbackStore.GetDevicePlayback("echo-1");
        Assert.Equal("Song 2", updated?.Stream.Title);
        Assert.Equal("Artist 2", updated?.Stream.Artist);
        Assert.Equal(DevicePlaybackStatus.Playing, updated?.Status);
        Assert.Equal("tok-1", updated?.Stream.Token);
    }

    [Fact]
    public async Task TouchDeviceAsync_DebouncesWritesWithinSixtySeconds()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        using var store = CreateDeviceStore(clock);
        await store.InitializeAsync();

        await store.TouchDeviceAsync("echo-debounce");
        var firstSeen = (await store.GetDeviceAsync("echo-debounce"))!.LastSeenUtc;

        clock.Advance(TimeSpan.FromSeconds(30));
        await store.TouchDeviceAsync("echo-debounce");
        Assert.Equal(firstSeen, (await store.GetDeviceAsync("echo-debounce"))!.LastSeenUtc);

        clock.Advance(TimeSpan.FromSeconds(31));
        await store.TouchDeviceAsync("echo-debounce");
        Assert.Equal(clock.GetUtcNow().UtcDateTime, (await store.GetDeviceAsync("echo-debounce"))!.LastSeenUtc);
    }

    [Fact]
    public async Task LegacyDevicesJsonWithoutLocale_LoadsCleanlyAndPersistsDiscoveredLocale()
    {
        Directory.CreateDirectory(_dataDirectory);
        var legacyJson = """
            [
              {
                "DeviceId": "echo-legacy",
                "FriendlyName": "Living Room Echo",
                "PlayerId": "player-living",
                "LastSeenUtc": "2026-12-25T10:00:00Z"
              }
            ]
            """;
        await File.WriteAllTextAsync(Path.Combine(_dataDirectory, "devices.json"), legacyJson);

        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 25, 10, 0, 10, TimeSpan.Zero));
        using (var store = CreateDeviceStore(clock))
        {
            await store.InitializeAsync();
            var legacy = await store.GetDeviceAsync("echo-legacy");
            Assert.NotNull(legacy);
            Assert.Null(legacy.Locale);

            await store.TouchDeviceAsync("echo-legacy", "it-IT");
            Assert.Equal("it-IT", (await store.GetDeviceAsync("echo-legacy"))?.Locale);

            await store.UpsertDeviceAsync("echo-legacy", "Renamed Echo", "player-living");
            Assert.Equal("it-IT", (await store.GetDeviceAsync("echo-legacy"))?.Locale);
        }

        using var reloaded = CreateDeviceStore(clock);
        await reloaded.InitializeAsync();
        var persisted = await reloaded.GetDeviceAsync("echo-legacy");
        Assert.Equal("Renamed Echo", persisted?.FriendlyName);
        Assert.Equal("it-IT", persisted?.Locale);
    }

    [Fact]
    public async Task HealthCheckSucceedsOnlyAfterInitialization()
    {
        using var store = CreateDeviceStore();
        Assert.False(await store.CheckHealthAsync());

        await store.InitializeAsync();
        Assert.True(await store.CheckHealthAsync());
    }

    [Theory]
    [InlineData(DevicePlaybackStatus.Starting, "\"Starting\"")]
    [InlineData(DevicePlaybackStatus.Playing, "\"Playing\"")]
    [InlineData(DevicePlaybackStatus.Paused, "\"Paused\"")]
    [InlineData(DevicePlaybackStatus.Stopped, "\"Stopped\"")]
    [InlineData(DevicePlaybackStatus.Finished, "\"Finished\"")]
    public void DevicePlaybackStatus_SerializesAndDeserializesAsExpectedString(
        DevicePlaybackStatus status,
        string expectedJson)
    {
        var json = JsonSerializer.Serialize(status);
        Assert.Equal(expectedJson, json);
        Assert.Equal(status, JsonSerializer.Deserialize<DevicePlaybackStatus>(json));
    }

    [Fact]
    public void RecentPlayerPush_ReturnsCandidateOnlyWhenSingleUnassignedAndWithinWindow()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var playbackStore = new InMemoryPlaybackStateStore(clock);
        var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "player-existing" };

        Assert.Null(playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        playbackStore.RecordPlayerPush("player-existing");
        Assert.Null(playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(2));
        playbackStore.RecordPlayerPush("player-new");
        Assert.Equal("player-new", playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(5));
        playbackStore.RecordPlayerPush("player-other");
        Assert.Null(playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal("player-other", playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Null(playbackStore.TryGetUnambiguousRecentPushPlayerId(assigned));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dataDirectory))
            Directory.Delete(_dataDirectory, recursive: true);
    }

    private JsonDeviceStore CreateDeviceStore(TimeProvider? timeProvider = null) =>
        new(Options.Create(new BridgeOptions
        {
            Authentication = new()
            {
                Username = "test",
                Password = "temporary-test-password"
            },
            Storage = new()
            {
                DataDirectory = _dataDirectory
            }
        }), timeProvider);

    private async Task<JsonDeviceStore> CreateInitializedDeviceStoreAsync()
    {
        var store = CreateDeviceStore();
        await store.InitializeAsync();
        return store;
    }
}
