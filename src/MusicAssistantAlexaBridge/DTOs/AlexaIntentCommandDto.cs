using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MusicAssistantAlexaBridge.DTOs;

public sealed record AlexaIntentCommandDto(
    [Required, StringLength(64)] string? Command,
    [Required, StringLength(256)][property: JsonPropertyName("player_id")] string? PlayerId,
    [Range(0.0, 1.0)][property: JsonPropertyName("volume_level")] double? VolumeLevel = null);
