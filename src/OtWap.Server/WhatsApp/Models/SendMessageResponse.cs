using System.Text.Json.Serialization;

namespace OtWap.Server.WhatsApp.Models;

public record SendMessageResponse
{
    [JsonPropertyName("messages")]
    public List<MessageIdEntry>? Messages { get; init; }

    [JsonIgnore]
    public string? MessageId => Messages?.FirstOrDefault()?.Id;
}

public record MessageIdEntry
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;
}
