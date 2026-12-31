using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;

namespace MusicAssistantAlexaBridge.Storage.Json;

internal sealed record JsonDeviceEntry(
    string DeviceId,
    string FriendlyName,
    string PlayerId,
    DateTime LastSeenUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Locale = null);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<JsonDeviceEntry>))]
internal sealed partial class StorageJsonContext : JsonSerializerContext;

public sealed class JsonDeviceStore : IDeviceStore, IDeviceStoreLifecycle, IDisposable
{
    private static readonly TimeSpan TouchPersistInterval = TimeSpan.FromSeconds(60);
    private readonly Lock _memoryLock = new();
    private readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly string _dataDirectory;
    private readonly string _devicesFilePath;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, JsonDeviceEntry> _devices = new(StringComparer.Ordinal);
    private bool _initialized;

    public JsonDeviceStore(IOptions<BridgeOptions> cfg, TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dataDirectory = cfg.Value.Storage.DataDirectory;
        _devicesFilePath = Path.Combine(_dataDirectory, "devices.json");
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_dataDirectory);

            if (File.Exists(_devicesFilePath))
            {
                await using var stream = File.OpenRead(_devicesFilePath);
                var loaded = await JsonSerializer.DeserializeAsync(
                    stream,
                    StorageJsonContext.Default.ListJsonDeviceEntry,
                    cancellationToken);

                lock (_memoryLock)
                {
                    _devices.Clear();
                    if (loaded is not null)
                    {
                        foreach (var device in loaded)
                        {
                            if (!string.IsNullOrWhiteSpace(device.DeviceId))
                                _devices[device.DeviceId] = device;
                        }
                    }
                }
            }

            _initialized = true;
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_initialized && Directory.Exists(_dataDirectory));

    public async Task TouchDeviceAsync(
        string? deviceId,
        string? locale = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;

        var normalizedLocale = NormalizeLocale(locale);
        var now = UtcNow();
        lock (_memoryLock)
        {
            if (_devices.TryGetValue(deviceId, out var existing) &&
                !ShouldPersistTouch(existing, normalizedLocale, now))
                return;
        }

        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            now = UtcNow();
            List<JsonDeviceEntry> snapshot;
            lock (_memoryLock)
            {
                if (_devices.TryGetValue(deviceId, out var existing))
                {
                    if (!ShouldPersistTouch(existing, normalizedLocale, now))
                        return;

                    _devices[deviceId] = existing with
                    {
                        LastSeenUtc = now,
                        Locale = normalizedLocale ?? existing.Locale
                    };
                }
                else
                {
                    _devices[deviceId] = new JsonDeviceEntry(deviceId, "New Echo", "", now, normalizedLocale);
                }

                snapshot = SnapshotDevicesLocked();
            }

            await PersistDevicesAsync(snapshot, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public async Task UpsertDeviceAsync(
        string deviceId,
        string friendlyName,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        var trimmedId = deviceId.Trim();
        var trimmedName = friendlyName.Trim();
        var trimmedPlayer = playerId.Trim();

        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            List<JsonDeviceEntry> snapshot;
            lock (_memoryLock)
            {
                var hasExisting = _devices.TryGetValue(trimmedId, out var existing);
                var lastSeen = hasExisting ? existing!.LastSeenUtc : UtcNow();
                _devices[trimmedId] = new JsonDeviceEntry(
                    trimmedId,
                    trimmedName,
                    trimmedPlayer,
                    lastSeen,
                    existing?.Locale);
                snapshot = SnapshotDevicesLocked();
            }

            await PersistDevicesAsync(snapshot, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public async Task RemoveDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;
        var trimmed = deviceId.Trim();

        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            bool removed;
            List<JsonDeviceEntry> snapshot;
            lock (_memoryLock)
            {
                removed = _devices.Remove(trimmed);
                snapshot = removed ? SnapshotDevicesLocked() : [];
            }

            if (removed)
                await PersistDevicesAsync(snapshot, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public Task<DeviceMappingDto?> GetDeviceAsync(
        string? deviceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Task.FromResult<DeviceMappingDto?>(null);

        lock (_memoryLock)
        {
            return Task.FromResult(
                _devices.TryGetValue(deviceId, out var entry)
                    ? ToDto(entry)
                    : null);
        }
    }

    public Task<IReadOnlyList<DeviceMappingDto>> GetAllDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        lock (_memoryLock)
        {
            IReadOnlyList<DeviceMappingDto> ordered = _devices.Values
                .OrderByDescending(d => d.LastSeenUtc)
                .ThenBy(d => d.DeviceId, StringComparer.Ordinal)
                .Select(ToDto)
                .ToList();
            return Task.FromResult(ordered);
        }
    }

    public void Dispose() => _fileLock.Dispose();

    private static DeviceMappingDto ToDto(JsonDeviceEntry entry) =>
        new(entry.DeviceId, entry.FriendlyName, entry.PlayerId, entry.LastSeenUtc, entry.Locale);

    private static string? NormalizeLocale(string? locale) =>
        string.IsNullOrWhiteSpace(locale) ? null : locale.Trim();

    private static bool ShouldPersistTouch(JsonDeviceEntry existing, string? normalizedLocale, DateTime now)
    {
        var localeChanged = normalizedLocale is not null &&
            !string.Equals(existing.Locale, normalizedLocale, StringComparison.OrdinalIgnoreCase);
        return localeChanged || now - existing.LastSeenUtc >= TouchPersistInterval;
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private List<JsonDeviceEntry> SnapshotDevicesLocked() =>
        _devices.Values
            .OrderBy(d => d.DeviceId, StringComparer.Ordinal)
            .ToList();

    private async Task PersistDevicesAsync(
        List<JsonDeviceEntry> devices,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_dataDirectory);
        var tempPath = Path.Combine(_dataDirectory, $"devices.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    devices,
                    StorageJsonContext.Default.ListJsonDeviceEntry,
                    cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _devicesFilePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
            throw;
        }
    }
}
