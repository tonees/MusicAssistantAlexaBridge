using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record StreamPayloadDto(
    [Required, StringLength(4096)] string StreamUrl,
    [StringLength(256)] string? Title = null,
    [StringLength(256)] string? Artist = null,
    [StringLength(256)] string? Album = null,
    [StringLength(4096)] string? ImageUrl = null,
    [StringLength(256)] string? PlayerId = null,
    DateTime? UpdatedAtUtc = null,
    string? Token = null,
    long OffsetInMilliseconds = 0,
    [property: JsonIgnore] string? LocalImageUrl = null);
