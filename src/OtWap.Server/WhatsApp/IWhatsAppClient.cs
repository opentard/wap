using OtWap.Server.WhatsApp.Models;

namespace OtWap.Server.WhatsApp;

public interface IWhatsAppClient
{
    Task<SendMessageResponse> SendTextMessageAsync(
        string recipientPhoneNumber,
        string text,
        CancellationToken cancellationToken = default);

    Task<SendMessageResponse> SendMediaMessageAsync(
        string recipientPhoneNumber,
        string mediaType,
        string mediaUrl,
        string? caption = null,
        string? filename = null,
        CancellationToken cancellationToken = default);

    Task<SendMessageResponse> SendMediaByIdAsync(
        string recipientPhoneNumber,
        string mediaType,
        string mediaId,
        string? caption = null,
        string? filename = null,
        CancellationToken cancellationToken = default);

    Task<MediaUploadResponse> UploadMediaAsync(
        byte[] fileBytes,
        string mimeType,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<(byte[] Data, string MimeType, string FileName)> DownloadMediaAsync(
        string mediaId,
        CancellationToken cancellationToken = default);

    Task<SendMessageResponse> SendGroupTextMessageAsync(
        string groupId,
        string text,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GroupInfo>> ListGroupsAsync(
        CancellationToken cancellationToken = default);
}
