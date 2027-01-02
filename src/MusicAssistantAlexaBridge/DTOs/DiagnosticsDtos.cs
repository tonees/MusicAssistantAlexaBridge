using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record DiagnosticsConfigurationDto(
    bool SkillIdConfigured,
    bool SkillHostnameConfigured,
    bool StreamHostnameConfigured,
    bool VerifySignature,
    bool MusicAssistantApiConfigured,
    bool MusicAssistantApiReachable,
    bool MusicAssistantTokenConfigured,
    bool HomeAssistantConfigured,
    bool TrustIngress,
    int RefreshIntervalSeconds);

public sealed record DiagnosticsStreamDto(
    bool Present,
    string? PathKind,
    DateTime? UpdatedAtUtc,
    bool HasTitle,
    bool HasArtist,
    bool HasAlbum,
    bool HasPublicArtwork,
    bool HasLocalArtwork);

public sealed record DiagnosticsDeviceDto(
    int Index,
    bool Linked,
    bool? PlayerVerified,
    string? Locale,
    DateTime LastSeenUtc,
    DevicePlaybackStatus? PlaybackStatus,
    bool HasArtwork);

public sealed record DiagnosticsDevicesSummaryDto(
    int Total,
    int Linked,
    int Unlinked,
    IReadOnlyList<DiagnosticsDeviceDto> Items);

public sealed record DiagnosticsResponseDto(
    DateTime GeneratedAtUtc,
    string Version,
    string Runtime,
    string Os,
    DiagnosticsConfigurationDto Configuration,
    DiagnosticsStreamDto LatestStream,
    DiagnosticsDevicesSummaryDto Devices,
    IReadOnlyList<DashboardInvocationDto> RecentInvocations);
