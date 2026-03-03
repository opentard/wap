namespace OtWap.Server.MessageStore;

public record StoredMessage
{
    public required string MessageId { get; init; }
    public required string FromPhoneNumber { get; init; }
    public required string SenderName { get; init; }
    public required string MessageType { get; init; }
    public string? TextBody { get; init; }
    public string? MediaId { get; init; }
    public string? MediaMimeType { get; init; }
    public string? MediaCaption { get; init; }
    public string? GroupId { get; init; }
    public required DateTimeOffset ReceivedAt { get; init; }
}
