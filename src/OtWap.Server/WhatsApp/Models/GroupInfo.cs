using System.Text.Json.Serialization;

namespace OtWap.Server.WhatsApp.Models;

public record GroupInfo
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("admin")]
    public string? Admin { get; init; }
}
