using System.ComponentModel.DataAnnotations;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record UpsertDeviceRequestDto(
    [Required, StringLength(256)] string DeviceId,
    [StringLength(256)] string? FriendlyName,
    [StringLength(256)] string? PlayerId);
