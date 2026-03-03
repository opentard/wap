using System.Text.Json.Serialization;

namespace OtWap.Server.WhatsApp.Models;

public record BridgeWebhookPayload
{
    [JsonPropertyName("messages")]
    public List<WebhookMessage>? Messages { get; init; }
}

public record WebhookMessage
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("from")]
    public string From { get; init; } = string.Empty;

    [JsonPropertyName("senderName")]
    public string? SenderName { get; init; }

    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; init; }

    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    [JsonPropertyName("text")]
    public WebhookTextBody? Text { get; init; }

    [JsonPropertyName("image")]
    public WebhookMedia? Image { get; init; }

    [JsonPropertyName("document")]
    public WebhookMedia? Document { get; init; }

    [JsonPropertyName("audio")]
    public WebhookMedia? Audio { get; init; }

    [JsonPropertyName("video")]
    public WebhookMedia? Video { get; init; }

    [JsonPropertyName("group_id")]
    public string? GroupId { get; init; }
}

public record WebhookTextBody
{
    [JsonPropertyName("body")]
    public string? Body { get; init; }
}

public record WebhookMedia
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("mime_type")]
    public string? MimeType { get; init; }

    [JsonPropertyName("caption")]
    public string? Caption { get; init; }

    [JsonPropertyName("filename")]
    public string? Filename { get; init; }
}
