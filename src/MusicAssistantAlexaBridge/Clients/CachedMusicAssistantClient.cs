using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Clients;

public sealed class CachedMusicAssistantClient(
    IHttpClientFactory httpClientFactory,
    IOptions<BridgeOptions> cfg,
    ILogger<MusicAssistantClient> logger,
    TimeProvider timeProvider) : IMusicAssistantClient, IDisposable
{
    public const string HttpClientName = "MusicAssistant";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ConnectionCheckTimeout = TimeSpan.FromSeconds(3);

    private readonly Lock _cacheLock = new();
    private readonly SemaphoreSlim _playersRefreshLock = new(1, 1);
    private readonly SemaphoreSlim _healthRefreshLock = new(1, 1);
    private DateTimeOffset _playersExpiresAtUtc;
    private IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>? _cachedPlayers;
    private bool _hasCachedPlayers;

    private DateTimeOffset _healthExpiresAtUtc;
    private bool _cachedHealthy;
    private bool _hasCachedHealth;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.ApiUrl);

    public Task<bool> SendPlayerCommandAsync(
        string playerId,
        MusicAssistantPlayerCommand command,
        CancellationToken cancellationToken = default) =>
        CreateClient().SendPlayerCommandAsync(playerId, command, cancellationToken);

    public Task<MusicAssistantQueueProbeResult> GetActiveQueueAsync(
        string playerId,
        CancellationToken cancellationToken = default) =>
        CreateClient().GetActiveQueueAsync(playerId, cancellationToken);

    public Task<bool> ResumeQueueAsync(
        string queueId,
        CancellationToken cancellationToken = default) =>
        CreateClient().ResumeQueueAsync(queueId, cancellationToken);

    public Task<bool> PlayQueueIndexAsync(
        string queueId,
        int index,
        CancellationToken cancellationToken = default) =>
        CreateClient().PlayQueueIndexAsync(queueId, index, cancellationToken);

    public Task<bool> SetQueueRepeatAsync(
        string queueId,
        MusicAssistantRepeatMode repeatMode,
        CancellationToken cancellationToken = default) =>
        CreateClient().SetQueueRepeatAsync(queueId, repeatMode, cancellationToken);

    public Task<bool> SetQueueShuffleAsync(
        string queueId,
        bool shuffleEnabled,
        CancellationToken cancellationToken = default) =>
        CreateClient().SetQueueShuffleAsync(queueId, shuffleEnabled, cancellationToken);

    public async Task<bool> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return false;

        var now = timeProvider.GetUtcNow();
        lock (_cacheLock)
        {
            if (_hasCachedHealth && now < _healthExpiresAtUtc)
                return _cachedHealthy;
        }

        await _healthRefreshLock.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            lock (_cacheLock)
            {
                if (_hasCachedHealth && now < _healthExpiresAtUtc)
                    return _cachedHealthy;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ConnectionCheckTimeout);
            var healthy = await CreateClient().CheckConnectionAsync(timeoutCts.Token);

            lock (_cacheLock)
            {
                _cachedHealthy = healthy;
                _hasCachedHealth = true;
                _healthExpiresAtUtc = timeProvider.GetUtcNow().Add(CacheDuration);
            }

            return healthy;
        }
        finally
        {
            _healthRefreshLock.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, MusicAssistantPlayerStateDto>?> GetPlayersAsync(
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return null;

        var now = timeProvider.GetUtcNow();
        lock (_cacheLock)
        {
            if (_hasCachedPlayers && now < _playersExpiresAtUtc)
                return _cachedPlayers;
        }

        await _playersRefreshLock.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            lock (_cacheLock)
            {
                if (_hasCachedPlayers && now < _playersExpiresAtUtc)
                    return _cachedPlayers;
            }

            var players = await CreateClient().GetPlayersAsync(cancellationToken);

            lock (_cacheLock)
            {
                _cachedPlayers = players;
                _hasCachedPlayers = true;
                _playersExpiresAtUtc = timeProvider.GetUtcNow().Add(CacheDuration);
            }

            return players;
        }
        finally
        {
            _playersRefreshLock.Release();
        }
    }

    private MusicAssistantClient CreateClient() =>
        new(httpClientFactory.CreateClient(HttpClientName), cfg, logger);

    public Task<ArtworkFetchResult> GetArtworkAsync(
        Uri artworkUri,
        CancellationToken cancellationToken = default) =>
        CreateClient().GetArtworkAsync(artworkUri, cancellationToken);

    public void Dispose()
    {
        _playersRefreshLock.Dispose();
        _healthRefreshLock.Dispose();
    }
}
