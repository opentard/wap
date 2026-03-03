using System.Text.Json.Serialization;

namespace OtWap.Server.WhatsApp.Models;

public record MediaUploadResponse
{
    [JsonPropertyName("id")]
    public string MediaId { get; init; } = string.Empty;
}
